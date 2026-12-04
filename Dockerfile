# syntax=docker/dockerfile:1

# ---- Build stage ------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /source

# Restore first (cached layer as long as project files do not change).
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/DevicesApi/DevicesApi.csproj src/DevicesApi/
RUN dotnet restore src/DevicesApi/DevicesApi.csproj

COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/DevicesApi/DevicesApi.csproj \
    --configuration Release \
    --no-restore \
    --output /app \
    /p:UseAppHost=false

# ---- Runtime stage ----------------------------------------------------------
# Chiseled image: no shell or package manager, runs as non-root by default.
FROM mcr.microsoft.com/dotnet/aspnet:9.0-noble-chiseled AS runtime
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "DevicesApi.dll"]
