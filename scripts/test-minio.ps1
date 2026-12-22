$composeJson = docker compose config --format json minio

if ($LASTEXITCODE -ne 0) {
    throw "Could not resolve the MinIO configuration."
}

$minioEnv = ($composeJson | ConvertFrom-Json).services.minio.environment

if ([string]::IsNullOrWhiteSpace($minioEnv.MINIO_ROOT_USER) -or
    [string]::IsNullOrWhiteSpace($minioEnv.MINIO_ROOT_PASSWORD)) {
    throw "Set MINIO_ROOT_USER and MINIO_ROOT_PASSWORD in .env."
}

$env:MINIO_ROOT_USER = $minioEnv.MINIO_ROOT_USER
$env:MINIO_ROOT_PASSWORD = $minioEnv.MINIO_ROOT_PASSWORD

dotnet test .\expense_management_app.Tests\expense_management_app.Tests.csproj --filter "FullyQualifiedName~MinioObjectStorageTests"
exit $LASTEXITCODE

# pwsh -NoProfile -File .\scripts\test-minio.ps1