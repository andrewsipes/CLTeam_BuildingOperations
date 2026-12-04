param([switch]$AllowCiEngine)
$ErrorActionPreference = 'Stop'
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw 'Install/start Rancher Desktop with dockerd (moby) and its Docker CLI integration. Docker Desktop is not supported.'
}
$engine = & docker info --format '{{.OperatingSystem}}|{{.Name}}' 2>$null
if ($LASTEXITCODE -ne 0) { throw 'Cannot connect to Rancher Desktop. Start it with dockerd (moby), wait for readiness, and select its Docker endpoint (often the default context on Windows).' }
$description = $engine -join ''
if ($description -match '(?i)docker desktop') {
    throw 'Docker Desktop is not supported. Quit it, then start Rancher Desktop with dockerd (moby) and select its Docker endpoint (often the default context on Windows). Changing the context alone does not start Rancher. No containers were started.'
}
if ($description -notmatch '(?i)rancher' -and -not ($AllowCiEngine -and $env:GITHUB_ACTIONS -eq 'true')) {
    throw 'The selected engine is not identifiable as Rancher Desktop. Select its Docker context yourself; no containers were started.'
}
