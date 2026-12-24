FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra@sha256:ec3eec864c197dc642d95cb0c5439cf4c8b8b2d12a1de3d93438580f3dace63e AS base
WORKDIR /app
EXPOSE 8080

FROM ubuntu:24.04@sha256:168a88cc61bdd95c8f871e3903d4e0a525e340c2b28a70dadd6d1503ecc7c391 AS runtime-libc
WORKDIR /runtime-libc
COPY --from=base /var/lib/dpkg/status base-status
COPY --from=base /etc/ssl/certs/ca-certificates.crt /etc/ssl/certs/ca-certificates.crt
# Retain the pinned package when the live Ubuntu archive advances.
RUN apt-get update -o APT::Update::Error-Mode=any --snapshot 20261222T180000Z \
    && apt-get download --snapshot 20261222T180000Z libc6=2.39-0ubuntu8.13 \
    && mkdir -p rootfs/var/lib/dpkg/info control \
    && dpkg-deb --extract libc6_*.deb rootfs \
    && dpkg-deb --control libc6_*.deb control \
    && awk 'BEGIN { RS = ""; ORS = "\n\n" } !/^Package: libc6\n/' base-status > rootfs/var/lib/dpkg/status \
    && cat control/control >> rootfs/var/lib/dpkg/status \
    && cp control/md5sums "rootfs/var/lib/dpkg/info/libc6:$(dpkg --print-architecture).md5sums"

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-resolute@sha256:825d585ec4050d57b672947fb76ecd299c780d65142daada24b20b13cbadcca3 AS build
WORKDIR /src
COPY ["backend.csproj", "."]
ARG NUGET_SOURCE=https://packagefeedproxy.microsoft.io/nuget/v3/index.json
RUN dotnet restore "backend.csproj" --source "$NUGET_SOURCE"
COPY . .
WORKDIR "/src/"
RUN dotnet build "backend.csproj" -c Release --no-restore -o /app/build

FROM build AS publish
RUN dotnet publish "backend.csproj" -c Release --no-restore -o /app/publish && mkdir -p /app/keys

FROM base AS final
ARG DELIVERY_BUILD_ID
ENV DELIVERY_BUILD_ID=${DELIVERY_BUILD_ID}
COPY --from=runtime-libc /runtime-libc/rootfs/ /
WORKDIR /app
COPY --from=publish /app/publish .
COPY --from=publish --chown=app:app /app/keys /keys
ENTRYPOINT ["dotnet", "backend.dll"]