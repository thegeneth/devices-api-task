# syntax=docker/dockerfile:1

# ---- Build stage ------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /source

# Restore first (cached layer as long as project files do not change).
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY .config/dotnet-tools.json .config/
COPY src/DevicesApi/DevicesApi.csproj src/DevicesApi/
RUN dotnet restore src/DevicesApi/DevicesApi.csproj && dotnet tool restore

COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/DevicesApi/DevicesApi.csproj \
    --configuration Release \
    --no-restore \
    --output /app \
    /p:UseAppHost=false

# ---- Migration bundle -------------------------------------------------------
# Self-contained executable that applies pending EF Core migrations and exits.
FROM build AS bundle
ARG TARGETARCH
RUN rid="$(if [ "$TARGETARCH" = "arm64" ]; then echo linux-arm64; else echo linux-x64; fi)" \
    && dotnet ef migrations bundle \
    --project src/DevicesApi/DevicesApi.csproj \
    --configuration Release \
    --self-contained --target-runtime "$rid" \
    --output /bundle/efbundle

FROM mcr.microsoft.com/dotnet/runtime-deps:9.0-noble-chiseled AS migrator
WORKDIR /bundle
COPY --from=bundle /bundle/efbundle .
USER $APP_UID
ENTRYPOINT ["./efbundle"]

# ---- Runtime stage (default target) -----------------------------------------
# Chiseled image: no shell or package manager, runs as non-root by default.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS runtime
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "DevicesApi.dll"]
