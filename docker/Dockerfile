# ============================================================
# TradingCompanion - Production Dockerfile
# Multi-stage build: restore → build → publish → runtime
# ============================================================

# --- Stage 1: Build ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy only .csproj files first (layer caching for restore)
COPY src/TradingCompanion.API/TradingCompanion.API.csproj src/TradingCompanion.API/
COPY src/TradingCompanion.Application/TradingCompanion.Application.csproj src/TradingCompanion.Application/
COPY src/TradingCompanion.Infrastructure/TradingCompanion.Infrastructure.csproj src/TradingCompanion.Infrastructure/
COPY src/TradingCompanion.Core/TradingCompanion.Core.csproj src/TradingCompanion.Core/
COPY src/TradingCompanion.Domain/TradingCompanion.Domain.csproj src/TradingCompanion.Domain/
COPY src/TradingCompanion.BuildingBlocks/TradingCompanion.BuildingBlocks.csproj src/TradingCompanion.BuildingBlocks/
COPY src/TradingCompanion.Shared/TradingCompanion.Shared.csproj src/TradingCompanion.Shared/
COPY Directory.Build.props .

# Copy solution file if exists (for full restore)
COPY TradingCompanion.slnx .

# Restore ALL projects (not just API — BuildingBlocks also needs restore)
RUN dotnet restore src/TradingCompanion.API/TradingCompanion.API.csproj && \
    dotnet restore src/TradingCompanion.BuildingBlocks/TradingCompanion.BuildingBlocks.csproj

# Restore ALL projects
RUN dotnet restore src/TradingCompanion.API/TradingCompanion.API.csproj && \
    dotnet restore src/TradingCompanion.BuildingBlocks/TradingCompanion.BuildingBlocks.csproj

# Copy source code
COPY src/ src/

# --- Stage 2: Publish (build + publish in one step) ---
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish src/TradingCompanion.API/TradingCompanion.API.csproj \
    -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# --- Stage 3: Runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

# Copy published output
COPY --from=publish /app/publish .

# Create logs directory
RUN mkdir -p /app/logs

# Expose ports
EXPOSE 8080

# Health check (use wget since curl may not be available in minimal image)
HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
    CMD wget -q --spider http://localhost:8080/health || exit 1

# Entry point
ENTRYPOINT ["dotnet", "TradingCompanion.API.dll"]
