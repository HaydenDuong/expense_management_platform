using Amazon.S3;
using Microsoft.Extensions.Options;
using expense_management_app.Infrastructure.Storage;
using expense_management_app.Services.Storage;
using Microsoft.EntityFrameworkCore;
using expense_management_app.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using expense_management_app.Models.Identity;
using expense_management_app.Options.Authentication;
using expense_management_app.Services.Authentication;
using expense_management_app.Options.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Amazon;

namespace expense_management_app.Infrastructure;

// This class holds extension methods for service registration
// Because this is an Infrastructure DI, so:
// Suitable for services that related to: database, storage, messaging, external services, file systems, cloud providers
public static class DependencyInjection
{
    // This method adds insfrastructure services and returns "IServiceCollection" so calls can be chained
    public static IServiceCollection AddInfrastructure(

        // This allow the call of: builder.Services.AddInfrastructure(builder.Configuration)
        // instead of: DependencyInjection.AddInfrastructure(builder.Services, builder.Configuration)
        this IServiceCollection services,

        // This must be pass-in because infrastructure layer needs config values, such as the PostgreSQL connection string
        IConfiguration configuration)
    {
        // Registers AppDbContext with option using PostgreSQL as a DI
        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseNpgsql(configuration.GetConnectionString("Postgres"));
        });

        // Registers Health Check service for connection to PostgreSQL DB from local machine.
        // AddDbContextCheck verifies that EF Core can connect to the configured PostgreSQL database
        // This marked complete for task: "Expose /health and include a DB connectivity check inside it"
        services
            .AddHealthChecks()
            .AddDbContextCheck<AppDbContext>();
        
        // Register ASP.NET Core PasswordHasher
        services.AddScoped<PasswordHasher<AppUser>>();

        // Register Jwt Service
        services.Configure<JwtOptions>(
            configuration.GetSection("Jwt")
        );

        services.AddScoped<IJwtTokenService, JwtTokenService>();

        services.AddScoped<IRefreshTokenService, RefreshTokenService>();

        // Loaded "Jwt" configuration value from "appsetting.Development.json into variable "jwtOptions" for simple interaction in the next step
        var jwtOptions = configuration
            .GetSection("Jwt")
            .Get<JwtOptions>()
            ?? throw new InvalidOperationException("JWT configuration is missing");

        // Register Jwt Authentication Service
        // "Teaches" DI how JWT validation works
        services
            
            // When an endpoint needs authentication, use Bearer token authentication by default
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            
            // This tells ASP.NET how to handle this Bearer token
            .AddJwtBearer(options =>
            {
                // This tell ASP.NET to keep claim names exactly as they appear in the JWT
                // Because ASP.NET can sometimes maps the defined claim names into older Microsoft claim names, like:
                // Further complicate the process
                options.MapInboundClaims = false;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    // Set this to "true" = making sure ASP.NET does not skip this validation rule
                    // Set to "false" = ASP.NET will skips that validation rule
                    ValidateIssuer = true,
                    ValidIssuer = jwtOptions.Issuer,

                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,

                    // For rejecting expired tokens
                    ValidateLifetime = true,

                    // Verify the token signature using the configured value of "Secret" key in "appsettings.Development.json"
                    // This is how the API knows:
                    // This token was created by someone who knows the "Secret" key.
                    // And this token was not modified after being issued
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(jwtOptions.Secret)
                    ),

                    // Do not allow extra grace time after token expiry
                    // Useful in distributed system, but not in the current setting
                    ClockSkew = TimeSpan.Zero
                };
            });

        // Allow the adding of [Authorize] to an HTTP endpoint
        services.AddAuthorization();

        // Register of Uploaded File Storage Option
        var storageProvider = configuration["Storage:Provider"] ?? "Local";

        switch(storageProvider)
        {
            case "Local":
            {   
                services
                    .AddOptions<LocalStorageOptions>()
                    .Bind(configuration.GetSection(LocalStorageOptions.SectionName))
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.RootPath),
                        "Local storage root path is required.")
                    .ValidateOnStart();
                
                // When something asks for `IObjectStorage`, supply it with a `LocalObjectStorage` instance.
                // `Scoped` means ASP.NET reuses that instance within the same HTTP request if it's requested more than once.
                services.AddScoped<IObjectStorage, LocalObjectStorage>();
                break;
            }
            case "Minio":
            {
                services
                    // STEP 1 - Tell ASP.NET Core where to get the MinIO settings.
                    //
                    // AddOptions<MinioStorageOptions>() sets up typed options for this class.
                    // SectionName is "Storage:Minio", so "Bind" : looks inside Storage within "appsettings.Development.json" for "Minio"
                    // and matches JSON keys to C# properties by name
                    //
                    // e.g: Storage:Minio:BucketName becomes options.Value.BucketName when we later ask DI for IOptions<MinioStorageOptions>.
                    .AddOptions<MinioStorageOptions>()
                    .Bind(configuration.GetSection(MinioStorageOptions.SectionName))

                    // Each Validate lambda returns true when its value contains usable text.
                    // ValidateOnStart runs these checks when the host starts in MinIO mode.
                    // The checks catch blank settings. 
                    // Uploading a receipt will verify that the server is reachable and accepts the credentials and bucket name.
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.Endpoint),
                        "Endpoint is required.")
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.BucketName),
                        "BucketName is required.")
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.AuthenticationRegion),
                        "AuthenticationRegion is required.")
                    .ValidateOnStart();

                // STEP 2: Read the credentials from the API process's configuration.
                //
                // For our current local Docker setup, these are the same environment variable names that the MinIO integration tests already use.
                // Read them here so the API fails at startup if either value is missing.
                var accessKey = configuration["MINIO_ROOT_USER"];
                var secretKey = configuration["MINIO_ROOT_PASSWORD"];

                if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
                {
                    throw new InvalidOperationException(
                        "Set MINIO_ROOT_USER and MINIO_ROOT_PASSWORD before starting the API in Minio mode."
                    );
                }

                // STEP 3: Give DI a way to create the SDK client.
                //
                // LocalObjectStorage uses System.IO to work with the local disk.
                // S3CompatibleObjectStorage sends requests to a server through an IAmazonS3 client,
                // so we must supply a client with the correct endpoint and credentials.
                //
                // Một bản API đang chạy (instance) là một lần mình chạy app, ví dụ
                // chạy dotnet run để API lắng nghe ở localhost:5089. Bản API này có thể
                // xử lý nhiều HTTP request và có bộ DI riêng để quản lý các object.
                // Nếu mình chạy thêm một bản ở cổng 5090, bản đó có DI và client riêng.
                //
                // serviceProvider => { ... } là hàm tạo client (factory).
                // serviceProvider là tham số DI truyền vào hàm để mình lấy dependency.
                // Lúc startup, dòng này đăng ký hàm. Đến lần đầu cần IAmazonS3,
                // DI mới gọi hàm và giữ lại client mà hàm trả về.
                //
                // Mình chọn AddSingleton vì các request của bản API này dùng chung
                // địa chỉ, cấu hình và credentials của MinIO. Ví dụ Alice upload và
                // Bob download bằng cùng một client. Mỗi lần gọi vẫn có key của riêng nó,
                // và khi upload thì stream cũng thuộc về lần gọi đó.
                services.AddSingleton<IAmazonS3>(serviceProvider =>
                {
                    // Resolve the options wrapper, then read the configured object
                    // inside it through .Value.
                    var options = serviceProvider
                        .GetRequiredService<IOptions<MinioStorageOptions>>()
                        .Value;

                    var clientConfig = new AmazonS3Config
                    {
                        // The server address, e.g. http://127.0.0.1:9000.
                        ServiceURL = options.Endpoint,

                        // Put the bucket in the URL path, e.g. /my-bucket/my-receipt.
                        ForcePathStyle = true,

                        // The SDK uses this region when signing requests.
                        AuthenticationRegion = options.AuthenticationRegion
                    };

                    // Same constructor we used in the integration tests. The endpoint
                    // above is what directs this AWS SDK client to our MinIO server.
                    return new AmazonS3Client(accessKey, secretKey, clientConfig);
                });

                // STEP 4: Give DI a way to create the storage implementation.
                //
                // LocalObjectStorage asks for IOptions<LocalStorageOptions>, the hosting
                // environment, and a logger. DI can resolve all three by type.
                // LocalObjectStorage then reads options.Value.RootPath itself.
                //
                // Our S3CompatibleObjectStorage asks for IAmazonS3 and a string bucketName.
                // DI can resolve IAmazonS3 now. The string parameter still needs a
                // specific value. Its name, bucketName, does not cause DI to look up
                // Storage:Minio:BucketName. We read that value here and pass it in.
                //
                // Một scope ở đây là phạm vi DI tạo cho một HTTP request.
                // Nếu DI cần IObjectStorage hai lần trong request upload của Alice,
                // nó trả lại cùng object A. Khi Alice gửi thêm một request download,
                // request mới có scope mới, nên DI tạo object B nếu cần storage.
                // Scope đi theo từng request, kể cả khi cả hai request đến từ cùng một user.
                //
                // Mình chọn AddScoped để IObjectStorage có cùng vòng đời như ở nhánh Local.
                // Object A và B đều lấy cùng client đã đăng ký AddSingleton ở trên.
                // Factory bên dưới ghép client đó với BucketName để tạo storage cho controller.
                services.AddScoped<IObjectStorage>(serviceProvider =>
                {
                    var client = serviceProvider.GetRequiredService<IAmazonS3>();
                    var options = serviceProvider
                        .GetRequiredService<IOptions<MinioStorageOptions>>()
                        .Value;
                    
                    // Same idea as "new S3CompatibleObjectStorage(client, bucketName)" in the
                    // test. This time the bucket name comes from the app's configuration.
                    return new S3CompatibleObjectStorage(client, options.BucketName);
                });
                
                break;
            }
            case "S3":
            {
                // "Where do we get the region and bucket name"
                // IOptions<S3StorageOptions> makes this available
                services
                    .AddOptions<S3StorageOptions>()
                    .Bind(configuration.GetSection(S3StorageOptions.SectionName))
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.Region),
                        "Region is required.")
                    .Validate(
                        options => !string.IsNullOrWhiteSpace(options.BucketName), 
                        "BucketName is required")
                    .ValidateOnStart();
                
                // Một bản API đang chạy (instance) là một lần mình chạy ứng dụng.
                // Ví dụ API ở localhost:5089 nhận request từ cả Alice và Bob.
                // Nếu chạy thêm bản thứ hai ở cổng 5090, mỗi bản có DI riêng và
                // tự tạo một AmazonS3Client khi cần. Cả hai vẫn có thể gọi cùng bucket S3.
                //
                // Mình chọn AddSingleton để các request trong cùng một bản API dùng
                // chung client AWS thay vì tạo lại client sau mỗi lần upload hoặc download.
                // Client dùng region đã cấu hình và credentials AWS của backend.
                // Ví dụ Alice và Bob gửi hai request với hai key khác nhau. Cả hai request
                // dùng cùng client, còn API kiểm tra quyền đối với từng receipt.
                //
                // services là nơi đăng ký với DI. serviceProvider => { ... } là hàm tạo
                // client, còn serviceProvider là tham số DI truyền vào để hàm lấy options.
                // DI gọi hàm khi cần client lần đầu và giữ lại client hàm trả về.
                services.AddSingleton<IAmazonS3>(serviceProvider =>
                {
                    // Đọc Region từ options để tạo client cho vùng AWS của bucket.
                    var options = serviceProvider
                        .GetRequiredService<IOptions<S3StorageOptions>>()
                        .Value;
                    
                    var region = RegionEndpoint.GetBySystemName(options.Region);

                    return new AmazonS3Client(region);
                });

                // Một scope ở đây là phạm vi DI tạo cho một HTTP request.
                // Ví dụ request 1 của Alice upload, request 2 của Alice download.
                // DI tạo storage A cho request 1 và storage B cho request 2 khi cần.
                // Nếu DI được hỏi IObjectStorage lần nữa trong request 1, nó trả lại A.
                //
                // Mình chọn AddScoped để giữ vòng đời storage theo request giống Local
                // và MinIO. Đây là lựa chọn khi đăng ký DI, không phải yêu cầu của S3.
                // Khi controller xin IObjectStorage, DI gọi hàm bên dưới. Hàm lấy
                // client singleton, đọc BucketName, rồi truyền cả hai vào constructor.
                // Storage A và B dùng chung client, mỗi lần gọi vẫn truyền key riêng.
                services.AddScoped<IObjectStorage>(serviceProvider =>
                {
                    var client = serviceProvider.GetRequiredService<IAmazonS3>();
                    var options = serviceProvider
                        .GetRequiredService<IOptions<S3StorageOptions>>()
                        .Value;
                    
                    // Constructor nhận IAmazonS3. Ở nhánh S3, client được cấu hình
                    // để gọi AWS, nên UploadAsync, DownloadAsync và DeleteAsync
                    // đều dùng bucket AWS với tên lấy từ S3StorageOptions.
                    return new S3CompatibleObjectStorage(client, options.BucketName);
                });

                break;
            }   
            default:
            {   
                throw new InvalidOperationException(
                    $"Unknown storage provider '{storageProvider}'. Use 'Local' or 'Minio'."
                );
            }
        }
        
        return services;
    }
}
