FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled-extra@sha256:c8dd08a50d8ffd19bd8da72edee05a7ac15b486a5b1869cf46fdb370bf1fbc76 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0.404-resolute@sha256:2d64f50ba64d62b05c0154d81a219f18f0dc5e71cb6c852199d4022edf4daec9 AS build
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
WORKDIR /app
COPY --from=publish /app/publish .
COPY --from=publish --chown=app:app /app/keys /keys
ENTRYPOINT ["dotnet", "backend.dll"]