$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'backend' 'backend.csproj'
$artifacts = Join-Path $root 'artifacts' 'openapi-build'
$destination = Join-Path $root 'docs' 'openapi'
$settings = @{
    ASPNETCORE_ENVIRONMENT = 'Testing'
    DOTNET_ENVIRONMENT = 'Testing'
    Auth__Mode = 'Entra'
    Jobs__Enabled = 'false'
    ConnectionStrings__Operations = 'Server=unused;Database=unused;Integrated Security=true'
}
$previous = @{}

try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    dotnet build $project --configuration Release --no-incremental --artifacts-path $artifacts `
        -p:OpenApiGenerateDocuments=true "-p:OpenApiDocumentsDirectory=$artifacts"
    if ($LASTEXITCODE -ne 0) { throw 'OpenAPI generation failed.' }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -LiteralPath (Join-Path $artifacts 'v1.json') -Destination $destination
}
finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name])
    }
}
