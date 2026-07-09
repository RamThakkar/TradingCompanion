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
COPY src/TradingCompanion.Shared/TradingCompanion.Shared.csproj src/TradingCompanion.Shared/
COPY Directory.Build.props .

# Restore dependencies (cached unless .csproj files change)
RUN dotnet restore src/TradingCompanion.API/TradingCompanion.API.csproj

# Copy source code and build
COPY src/ src/
RUN dotnet build src/TradingCompanion.API/TradingCompanion.API.csproj \
    -c $BUILD_CONFIGURATION --no-restore -o /app/build

# --- Stage 2: Publish ---
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish src/TradingCompanion.API/TradingCompanion.API.csproj \
    -c $BUILD_CONFIGURATION --no-build -o /app/publish /p:UseAppHost=false

# --- Stage 3: Runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

# Security: run as non-root user
RUN addgroup --system appgroup && adduser --system --ingroup appgroup appuser

WORKDIR /app

# Copy published output
COPY --from=publish /app/publish .

# Create logs directory with proper permissions
RUN mkdir -p /app/logs && chown -R appuser:appgroup /app/logs

# Switch to non-root user
USER appuser

# Expose ports
EXPOSE 8080

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=10s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

# Entry point
ENTRYPOINT ["dotnet", "TradingCompanion.API.dll"]
