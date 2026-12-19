# syntax=docker/dockerfile:1

# The SDK runs on the build machine and cross-compiles, so arm64 images build without emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG TARGETARCH
WORKDIR /src

# Restore first so the package layer is reused while only sources change.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Core/SharpId.Domain/SharpId.Domain.csproj src/Core/SharpId.Domain/
COPY src/Application/SharpId.Application/SharpId.Application.csproj src/Application/SharpId.Application/
COPY src/Infrastructure/SharpId.Infrastructure/SharpId.Infrastructure.csproj src/Infrastructure/SharpId.Infrastructure/
COPY src/Infrastructure/SharpId.Persistence/SharpId.Persistence.csproj src/Infrastructure/SharpId.Persistence/
COPY src/Infrastructure/SharpId.Persistence.PostgreSql/SharpId.Persistence.PostgreSql.csproj src/Infrastructure/SharpId.Persistence.PostgreSql/
COPY src/Infrastructure/SharpId.Persistence.SqlServer/SharpId.Persistence.SqlServer.csproj src/Infrastructure/SharpId.Persistence.SqlServer/
COPY src/API/SharpId.Api/SharpId.Api.csproj src/API/SharpId.Api/
RUN dotnet restore src/API/SharpId.Api/SharpId.Api.csproj -a $TARGETARCH

COPY src/ src/

# Declared after the restore, so a new version reuses the package layer.
ARG VERSION=0.0.0-dev
RUN dotnet publish src/API/SharpId.Api/SharpId.Api.csproj -a $TARGETARCH --configuration Release --no-restore --output /app -p:Version=$VERSION

# Non-root and shell-less; "extra" adds ICU and time zone data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app ./
EXPOSE 8080

# The image has no shell or curl, so the server probes itself; see docs/adr/0011-self-probe-health-check.md.
HEALTHCHECK --start-period=60s --interval=15s --timeout=5s --retries=4 CMD ["dotnet", "SharpId.Api.dll", "health", "ready"]
ENTRYPOINT ["dotnet", "SharpId.Api.dll"]
