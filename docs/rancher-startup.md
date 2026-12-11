# Rancher Desktop startup scripts

Use **PowerShell 7.5+ on Windows** for the standard setup. Bash equivalents are
available if you prefer them. Follow the [local setup](../README.md#start-locally),
including the private `.env`, then run the commands from the repository root.
Use Rancher Desktop with **dockerd (moby)**, not Docker Desktop. The local
frontend and API use HTTP. A generated development certificate is optional for
frontend HTTPS during Entra sign-in; ordinary local testing does not require it.

## Choose a launcher

For encrypted Windows password storage, initialize the
[CurrentUser DPAPI store](operations/secrets-and-identity.md#encrypted-windows-credentials)
once, preserving any existing database credentials, then use
`.\scripts\Deploy-Rancher.ps1 -RequireLocalSecrets -Seed`. Existing stores are
loaded automatically; `.env` remains for non-secret configuration. The Bash
launcher does not decrypt Windows stores.

The [PowerShell launcher](../scripts/Deploy-Rancher.ps1) and
[Bash launcher](../scripts/deploy-rancher.sh) build the web and API images from
source, start them with SQL Server, and wait for health before optional admin
provisioning and seeding. The Bash launcher requires `curl`, plus Python 3
if you request admin provisioning.

| What you want to do | PowerShell 7 (Windows) | Bash equivalent |
| --- | --- | --- |
| Start or rebuild without changing the admin | `.\scripts\Deploy-Rancher.ps1` | `bash scripts/deploy-rancher.sh` |
| First startup: bootstrap once and add synthetic data | `.\scripts\Deploy-Rancher.ps1 -Bootstrap -Seed` | `bash scripts/deploy-rancher.sh --bootstrap --seed` |
| Initialize a missing local admin after startup | `.\scripts\Deploy-Rancher.ps1 -EnsureLocalAdmin` | `bash scripts/deploy-rancher.sh --ensure-local-admin` |
| Initialize a missing local admin when Docker cannot reach npm | `.\scripts\Deploy-Rancher.ps1 -OfflineFrontend -EnsureLocalAdmin` | `bash scripts/deploy-rancher.sh --offline-frontend --ensure-local-admin` |
| Start a published version and initialize demo data | `.\scripts\Deploy-Rancher.ps1 -PublishedImages -EnsureLocalAdmin -Seed` | `bash scripts/deploy-rancher.sh --published-images --ensure-local-admin --seed` |

- Bootstrap is one-time and refuses to overwrite an existing administrator.
  Do not combine it with the repeatable local admin option.
- The repeatable option requires `Development` and `AUTH_MODE=Local`. It
  uses the configured local credentials when creating the first administrator;
  it does not change an enabled local admin's credentials or lockout. It fails
  if an administrator already exists but none is an enabled local account.
- Append `-Seed` or `--seed` for the full PX-08 dataset in `Development`/`Local`.
  Set `MSSQL_APP_PASSWORD` and `DEMO_PASSWORD` privately; seeding creates the
  Ana/Mihai/Ioana/Radu demo logins and preserves existing passwords/progress.
  See the [migration/seed runbook](architecture/migrations-and-seed.md).
- Use the same `-ProjectName` or `--project-name` each time if you override
  `clteam-building-operations`. A custom project name does not change the
  default ports (web 8090, API 8080). Keep the existing SQL volume and its
  credentials; changing `.env` does not reset them.

Plain `docker compose up --build` applies migrations but does not initialize an
administrator or seed data. Prefer a launcher for initialization: a standalone
`docker compose run --no-deps` command needs that project's SQL service running.
The one-shot `migrate` service must succeed before the API starts; the API
uses a separate limited SQL login, not `sa`. Do not run `backend --migrate`
with that limited runtime identity.

## Run a published version

When a matching frontend and backend image pair is available, set
`RELEASE_IMAGE_PREFIX` and `RELEASE_TAG` in `.env` or the calling shell. The
prefix is the common registry and repository path before `-frontend` and
`-backend` (for example `registry.example/building-operations`), and the tag
can be any published version for that pair. Authenticate to the registry
before running the launcher if the images are private.

Use the published-version command above to pull both images without building
them, start SQL, and initialize and seed a `Development`/`Local` database.
Do not combine the published-image flag with the offline frontend flag.
Use the checkout's startup configuration that matches the selected images.
To try an older version, use a separate Compose project with a fresh volume
and make sure the default ports are available; do not start it against a
newer version's SQL volume.

### Published tags and registry access

The [publishing workflow](../.github/workflows/publish-images.yml) uses
`clteambuildgoperationscontainerregistry.azurecr.io/building-operations` as the
image prefix. Preview uses the full commit SHA as the image tag. Both
image builds must pass the [image security gate](operations/security-scanning.md)
before publishing. A green publishing run also
verifies a fresh pull and smoke test and records both registry digests in
the run summary. Release uses `vMAJOR.MINOR.PATCH`, builds the exact commit
tagged on `main`, and requires CI and Release publishing approval. See the
[delivery flow](architecture/image-delivery.md).

For your local pulls, sign in to Azure with an account that has pull access,
then run:

```powershell
az acr login --name clteambuildgoperationscontainerregistry
```

### One-time CI setup

The workflow uses the `acr-preview` GitHub environment and its federated Azure
identity. Set `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, and `AZURE_SUBSCRIPTION_ID`
as environment configuration variables, not secrets. Use the
[GitHub OIDC setup for Azure](https://learn.microsoft.com/azure/developer/github/connect-from-azure-openid-connect)
with the immutable subject reported by the Preview Azure Login step:
`repo:andrewsipes@81642431/CLTeam_BuildingOperations@1470383736:environment:acr-preview`.
Grant the identity `AcrPush` on the registry, not the subscription,
and restrict `acr-preview` to the `preview` branch. No registry admin password
or client secret is needed.

For Release, use the separate `acr-release` environment and identity. Restrict
the environment to `v*` tags and require a reviewer other than the initiator.
Restrict creation and updates of those tags to trusted maintainers with a tag
ruleset. Set the same three configuration variable names on `acr-release` using
the Release identity, and configure registry-scoped `AcrPush` with the subject
`repo:andrewsipes@81642431/CLTeam_BuildingOperations@1470383736:environment:acr-release`.
Verify the setup on the next approved release tag after the workflow reaches
`main`; do not move an existing release tag to trigger the workflow.

See [Secrets and workload identity](operations/secrets-and-identity.md) for
the repository's secret-handling rules and the Release approval boundary.

### Smoke-test a registry tag locally

With Rancher Desktop running and PowerShell 7.5+ available, run:

```powershell
.\scripts\Test-PublishedImages.ps1 -ImagePrefix registry.example/building-operations -Tag 1.3.0
```

Use a prefix and tag that actually exist in your registry. Authenticate first
if needed. The check pulls both app images without building, allocates a
temporary loopback port and SQL volume, and verifies HTTP website readiness,
migrations, local admin provisioning, and the synthetic seed. It does not use your `.env`,
modify system certificate trust, or stop your existing Compose project.

If the team registry is not ready, you can test the same pull path with a
disposable loopback registry. From the configured checkout:

```powershell
$probe = "buildingops-registry-test-$([Guid]::NewGuid().ToString('N'))"
docker run --detach --name $probe --publish 127.0.0.1::5000 registry:3
$prefix = "$(docker port $probe 5000/tcp)/building-operations"
docker compose --project-name $probe build
foreach ($service in 'frontend', 'backend') {
    $image = "$prefix-${service}:local-test"
    docker tag "$probe-$service" $image
    docker push $image
    docker image rm $image
}
.\scripts\Test-PublishedImages.ps1 -ImagePrefix $prefix -Tag local-test
```

After testing, remove just the disposable registry and image tags:

```powershell
docker rm --force --volumes $probe
foreach ($service in 'frontend', 'backend') {
    docker image rm "$prefix-${service}:local-test" "$probe-$service"
}
```

## Offline frontend helpers

If registry access works from your shell but fails inside the Docker build,
prefer the launcher's offline flag. It downloads the locked packages from npm
in the host shell, builds the frontend with a temporary cache, and continues
startup without rebuilding it a second time.

For just the frontend image, use the
[PowerShell helper](../scripts/Build-FrontendOffline.ps1)
(`.\scripts\Build-FrontendOffline.ps1`) or the
[Bash helper](../scripts/build-frontend-offline.sh)
(`bash scripts/build-frontend-offline.sh`). Add `-Up` or `--up` to start the
stack as well. These helpers alone do not provision an admin or seed data.

Host Node.js and npm are required for these offline paths. Set `NPM_REGISTRY`
in the calling shell if you need an approved mirror with all locked packages.
Only the frontend npm install inside Docker is offline: image pulls and the API
build still need their normal network access. The helpers do not disable TLS
verification or change CI checks.

## Troubleshooting

<details>
<summary>Optional: Docker CLI in a WSL shell</summary>

Enable Rancher Desktop's WSL integration for your distribution. If the socket
is available but `docker` is missing or resolves to Docker Desktop's launcher,
you can select Rancher Desktop's bundled Linux CLI for the current shell. For
the default Windows installation:

```bash
rd='/mnt/c/Program Files/Rancher Desktop/resources/resources/linux'
export PATH="$rd/bin:$PATH"
export DOCKER_CONTEXT=default
unset DOCKER_HOST

command -v docker
docker info --format '{{.OperatingSystem}} | {{.Name}}'
docker compose version
```

Continue only if `docker info` identifies Rancher Desktop and Compose is
available. These settings are shell-local; they do not start an engine or
change which engine owns the Docker socket. If Docker Desktop still owns it,
quit Docker Desktop when it is safe to do so and recheck Rancher before
running a launcher.

</details>
