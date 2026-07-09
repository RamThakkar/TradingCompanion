# Dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 80
EXPOSE 443

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy csproj files and restore dependencies
COPY ["src/TradingCompanion.API/TradingCompanion.API.csproj", "src/TradingCompanion.API/"]
COPY ["src/TradingCompanion.Application/TradingCompanion.Application.csproj", "src/TradingCompanion.Application/"]
COPY ["src/TradingCompanion.Infrastructure/TradingCompanion.Infrastructure.csproj", "src/TradingCompanion.Infrastructure/"]
COPY ["src/TradingCompanion.Core/TradingCompanion.Core.csproj", "src/TradingCompanion.Core/"]
COPY ["src/TradingCompanion.Domain/TradingCompanion.Domain.csproj", "src/TradingCompanion.Domain/"]
COPY ["src/TradingCompanion.Shared/TradingCompanion.Shared.csproj", "src/TradingCompanion.Shared/"]
COPY ["tests/TradingCompanion.UnitTests/TradingCompanion.UnitTests.csproj", "tests/TradingCompanion.UnitTests/"]
COPY ["tests/TradingCompanion.IntegrationTests/TradingCompanion.IntegrationTests.csproj", "tests/TradingCompanion.IntegrationTests/"]

RUN dotnet restore "src/TradingCompanion.API/TradingCompanion.API.csproj"

# Copy everything else and build
COPY . .
WORKDIR "/src/src/TradingCompanion.API"
RUN dotnet build "./TradingCompanion.API.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
RUN dotnet publish "./TradingCompanion.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "TradingCompanion.API.dll"]