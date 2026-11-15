# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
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
RUN dotnet restore src/API/SharpId.Api/SharpId.Api.csproj

COPY src/ src/
RUN dotnet publish src/API/SharpId.Api/SharpId.Api.csproj --configuration Release --no-restore --output /app

# Non-root and shell-less; "extra" adds ICU and time zone data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "SharpId.Api.dll"]
