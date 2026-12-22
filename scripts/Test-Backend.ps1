param([switch]$KeepResults, [string]$Filter, [string]$MigrationBaseline, [switch]$CaptureIndexEvidence)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 12)
$network = "buildingops-test-$suffix"
$sql = "buildingops-sql-$suffix"
$password = "Test!$([Guid]::NewGuid().ToString('N'))aZ9"
$sdk = 'mcr.microsoft.com/dotnet/sdk:10.0.405-resolute@sha256:825d585ec4050d57b672947fb76ecd299c780d65142daada24b20b13cbadcca3'
$sqlImage = 'mcr.microsoft.com/mssql/server:2022-latest'

try {
    docker network create $network | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Failed to create the isolated test network.' }
    docker run --detach --name $sql --network $network --env ACCEPT_EULA=Y `
        --env "MSSQL_SA_PASSWORD=$password" $sqlImage | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Failed to start test SQL Server.' }

    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        docker exec $sql sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -Q "SELECT 1" -b -o /dev/null' 2>$null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Seconds 2
    }
    if (!$ready) { throw 'SQL Server did not become ready within 120 seconds.' }

    $connection = "Server=$sql;Database=BuildingOpsTests;User Id=sa;Password=$password;Encrypt=true;TrustServerCertificate=true"
    $arguments = @(
        'run', '--rm', '--network', $network,
        '--mount', "type=bind,source=$root,target=/src",
        '--mount', 'type=volume,source=clteam-nuget-build,target=/root/.nuget/packages',
        '--workdir', '/src', '--env', "TEST_SQL_CONNECTION=$connection",
        '--env', 'DOTNET_CLI_TELEMETRY_OPTOUT=1'
    )
    if ($MigrationBaseline) { $arguments += @('--env', "MIGRATION_BASELINE=$MigrationBaseline") }
    if ($CaptureIndexEvidence) { $arguments += @('--env', 'INDEX_EVIDENCE_DIRECTORY=/src/artifacts/index-tuning') }
    $arguments += @(
        $sdk,
        'dotnet', 'test', 'backend.Tests/backend.Tests.csproj', '--configuration', 'Release',
        '-p:RunAnalyzersDuringBuild=true', '--logger', 'console;verbosity=normal'
    )
    if ($KeepResults) { $arguments += @('--logger', 'trx', '--results-directory', '/src/artifacts/tests') }
    if ($Filter) { $arguments += @('--filter', $Filter) }
    & docker @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Backend tests failed.' }
}
finally {
    docker rm --force $sql 2>$null | Out-Null
    docker network rm $network 2>$null | Out-Null
}
