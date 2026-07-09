# TradingCompanion

Professional trading signal generation platform for Indian index derivatives (Nifty 50, Bank Nifty, Sensex). Evaluates 15 proprietary price-action setups across multiple timeframes and generates high-probability signals in real-time during market hours.

**Backtested:** 3 years of historical data with 60-70% success ratio on live results.

---

## Table of Contents

- [Architecture](#architecture)
- [Tech Stack](#tech-stack)
- [Project Structure](#project-structure)
- [Prerequisites](#prerequisites)
- [Local Setup](#local-setup)
- [Database Migrations](#database-migrations)
- [Configuration](#configuration)
- [Running the Application](#running-the-application)
- [Data Flow](#data-flow)
- [API Endpoints](#api-endpoints)
- [Trading Setups](#trading-setups)
- [Background Jobs](#background-jobs)
- [Docker Setup](#docker-setup)
- [Design Patterns](#design-patterns)

---

## Architecture

Clean Architecture with 6 layers:

```
┌────────────────────────────────────────────────────────────┐
│  Presentation: API Controllers + SignalR Hub + Dashboard    │
├────────────────────────────────────────────────────────────┤
│  Core: SignalEngine, 15 Setups, ProbabilityEngine,         │
│        CrashDetection, RegimeCalculator, Indicators        │
├────────────────────────────────────────────────────────────┤
│  Infrastructure: Angel One (Auth + WebSocket + Historical),│
│                  EF Core, Redis, Hangfire Jobs              │
├────────────────────────────────────────────────────────────┤
│  Domain: Entities, Enums, Interfaces (zero dependencies)   │
└────────────────────────────────────────────────────────────┘
```

**Data Flow (End-to-End):**

```
Angel One WebSocket (binary ticks)
    → Parse: token → symbol, LTP paise → rupees
    → Redis cache (price:{symbol})
    → SignalR broadcast to dashboard
    → MultiTimeframeCandleBuilder (1min, 5min, 15min)
    → On 15-min candle close:
        → Store in SQL Server
        → Fetch last 50 candles + DailyData
        → Build MarketContext (regime, VIX, ATR, ADX)
        → Run SignalEngine (15 setups evaluated)
        → ProbabilityEngine ranks by weighted score
        → Best signal broadcast via SignalR → Dashboard
```

---

## Tech Stack

| Component | Technology | Version |
|-----------|-----------|---------|
| Runtime | .NET | 10.0 |
| Framework | ASP.NET Core | 10.0 |
| ORM | Entity Framework Core | 10.0 |
| Database | SQL Server | 2022 |
| Cache | Redis | 7.0+ |
| Background Jobs | Hangfire | 1.8.23 |
| Real-Time | SignalR | 10.0 |
| Market Data | Angel One SmartAPI | v1 |
| Logging | Serilog (Console + File) | 9.0 |
| Auth (TOTP) | Otp.NET | 1.4.1 |

---

## Project Structure

```
TradingCompanion/
├── src/
│   ├── TradingCompanion.API/            # ASP.NET Core Web API
│   │   ├── Controllers/                 # REST API endpoints
│   │   ├── Hubs/                        # SignalR hub for real-time
│   │   ├── Middleware/                  # Exception, Logging, Auth
│   │   ├── Services/                    # SignalRService (event broadcaster)
│   │   ├── wwwroot/index.html           # Live dashboard (single page)
│   │   └── Program.cs                   # App configuration & pipeline
│   │
│   ├── TradingCompanion.Core/           # Business logic (HEART of system)
│   │   ├── Engine/
│   │   │   ├── SignalEngine.cs          # Orchestrates all setups
│   │   │   ├── ProbabilityEngine.cs     # Weighted scoring (30/25/25/20)
│   │   │   ├── ThreeTierConfirmationEngine.cs  # Anti-fakeout
│   │   │   ├── CrashDetectionEngine.cs # 5-condition crash detector
│   │   │   ├── RegimeCalculator.cs      # Market regime (4 factors)
│   │   │   ├── TechnicalIndicatorService.cs    # EMA, ATR, ADX, RSI, VWAP
│   │   │   └── PerformanceService.cs   # P&L metrics
│   │   └── Setups/                      # 15 trading setups
│   │       ├── SetupBase.cs             # Abstract base with helpers
│   │       ├── MorningTrend/            # Setup 1-7
│   │       ├── MorningScalps/           # Setup 3
│   │       ├── SecondHalf/              # Setup 8-10
│   │       ├── ExpiryDay/              # Setup 11-12
│   │       └── PremiumAlpha/           # Setup 13-15 (highest win rates)
│   │
│   ├── TradingCompanion.Domain/         # Entities, enums, interfaces (ZERO deps)
│   │   ├── Entities/                    # Candle, Signal, TradeJournal, DailyData...
│   │   ├── Enums/                       # SetupType(27), MarketRegime, TimeFrame...
│   │   └── Interfaces/
│   │       ├── Repositories/            # IRepository<T>, ISpecification<T>, IUnitOfWork
│   │       └── Services/               # ISignalEngine, IAngelOneService...
│   │
│   ├── TradingCompanion.Infrastructure/ # External concerns
│   │   ├── Cache/                       # RedisCacheService
│   │   ├── Data/
│   │   │   ├── Context/                 # EF Core DbContext
│   │   │   ├── Repositories/           # GenericRepository + entity-specific
│   │   │   ├── UnitOfWork/             # UnitOfWork implementation
│   │   │   └── SeedData/              # DatabaseSeeder (symbols + setup accuracies)
│   │   ├── External/
│   │   │   ├── AngelOne/               # Auth, Historical, WebSocket services
│   │   │   └── Hangfire/              # Job definitions + scheduler
│   │   └── Migrations/                 # EF Core migrations
│   │
│   ├── TradingCompanion.Application/    # (Future: DTOs, Validators, MediatR)
│   └── TradingCompanion.Shared/         # (Future: shared utilities)
│
├── tests/
│   ├── TradingCompanion.UnitTests/
│   └── TradingCompanion.IntegrationTests/
│
├── docker/
│   ├── Dockerfile
│   └── docker-compose.yml
│
└── TradingCompanion.slnx                # Solution file
```

---

## Prerequisites

| Requirement | Version | Purpose |
|-------------|---------|---------|
| .NET SDK | 10.0+ | Build & run |
| SQL Server | 2022 (or Express/LocalDB) | Primary database |
| Redis | 7.0+ | Cache + real-time state |
| Angel One Account | SmartAPI enabled | Market data source |

**Angel One Setup:**
1. Open Angel One demat account
2. Enable SmartAPI from [smartapi.angelone.in](https://smartapi.angelone.in)
3. Generate API Key
4. Set up TOTP (Google Authenticator) and note the secret key

---

## Local Setup

### 1. Clone the repository

```bash
git clone https://github.com/RamThakkar/TradingCompanion.git
cd TradingCompanion
```

### 2. Install .NET 10 SDK

Download from: https://dotnet.microsoft.com/download/dotnet/10.0

Verify:
```bash
dotnet --version
# Should show 10.x.x
```

### 3. Install SQL Server

**Option A: SQL Server Express (Windows)**
```bash
# Download from https://www.microsoft.com/en-us/sql-server/sql-server-downloads
# Install with default instance name: .\SQLExpress
```

**Option B: Docker (Any OS)**
```bash
docker run -e "ACCEPT_EULA=Y" -e "SA_PASSWORD=YourStrong@Password" \
  -p 1433:1433 --name trading-sql \
  -d mcr.microsoft.com/mssql/server:2022-latest
```

### 4. Install Redis

**Option A: Docker (recommended)**
```bash
docker run -p 6379:6379 --name trading-redis -d redis:7-alpine
```

**Option B: Windows**
Download from: https://github.com/microsoftarchive/redis/releases

### 5. Restore NuGet packages

```bash
dotnet restore
```

### 6. Configure credentials

Create the file `src/TradingCompanion.API/appsettings.Development.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=.\\SQLExpress;Database=TradingCompanion;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True;"
  },
  "Redis": {
    "ConnectionString": "localhost:6379,abortConnect=false"
  },
  "AngelOne": {
    "ClientCode": "YOUR_CLIENT_CODE",
    "ClientPIN": "YOUR_PIN",
    "TOTPSecret": "YOUR_TOTP_SECRET_FROM_AUTHENTICATOR_SETUP",
    "APIKey": "YOUR_API_KEY_FROM_SMARTAPI_DASHBOARD",
    "FeedToken": ""
  }
}
```

> This file is in `.gitignore` and will NOT be committed.

### 7. Apply database migrations

```bash
cd src/TradingCompanion.Infrastructure
dotnet ef database update --startup-project ../TradingCompanion.API
```

Or from the solution root:
```bash
dotnet ef database update \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API
```

### 8. Run the application

```bash
cd src/TradingCompanion.API
dotnet run
```

The app will:
1. Apply any pending migrations automatically
2. Seed the database (3 symbols + 27 setup accuracies)
3. Start the Angel One WebSocket connection
4. Begin receiving live ticks during market hours (9:15 AM - 3:30 PM IST)

**Access points:**
- Dashboard: http://localhost:5000/index.html
- Swagger: http://localhost:5000/swagger
- Hangfire: http://localhost:5000/hangfire (admin/admin)
- Health: http://localhost:5000/health

---

## Database Migrations

### Create a new migration

```bash
cd src/TradingCompanion.Infrastructure

dotnet ef migrations add <MigrationName> \
  --startup-project ../TradingCompanion.API \
  --output-dir Migrations
```

### Apply migrations

```bash
dotnet ef database update --startup-project ../TradingCompanion.API
```

### Remove last migration (if not applied)

```bash
dotnet ef migrations remove --startup-project ../TradingCompanion.API
```

### Generate SQL script (for production)

```bash
dotnet ef migrations script --startup-project ../TradingCompanion.API \
  --output migrations.sql --idempotent
```

> **Note:** The app auto-applies migrations on startup in Development environment. For production, use the SQL script approach.

---

## Configuration

### appsettings.json (committed - safe defaults)

Contains placeholder values and non-sensitive configuration.

### appsettings.Development.json (gitignored - your credentials)

Contains real Angel One credentials, connection strings for your local DB/Redis.

### Key Configuration Sections

| Section | Purpose |
|---------|---------|
| `ConnectionStrings:DefaultConnection` | SQL Server connection |
| `Redis:ConnectionString` | Redis connection |
| `AngelOne:ClientCode` | Your Angel One client ID |
| `AngelOne:ClientPIN` | Your trading PIN |
| `AngelOne:TOTPSecret` | Base32 TOTP secret from authenticator setup |
| `AngelOne:APIKey` | SmartAPI key from dashboard |
| `Serilog` | Log levels and output sinks |

---

## Running the Application

### Development

```bash
dotnet run --project src/TradingCompanion.API
```

### Watch mode (auto-restart on changes)

```bash
dotnet watch run --project src/TradingCompanion.API
```

### Docker

```bash
cd docker
docker-compose up -d
```

This starts: SQL Server + Redis + API + Hangfire worker.

---

## Data Flow

### Historical Data (One-time backfill)

```
CandleBackfillJob (Hangfire background)
  → Angel One REST API: POST /rest/secure/angelbroking/historical/v1/getCandleData
  → Fetches in chunks (30 days for 1min, 200 days for 15min, 2000 days for daily)
  → Rate limited: 3 requests/second
  → Deduplicates via HasCandleAsync before insert
  → Stores: 3 years Daily + 6 months 15-min + 1 month 5-min
```

### Daily Pre-Market (8:45 AM IST)

```
DailyDataFetcherJob
  → Reads last 50 daily candles from DB
  → Calculates: EMA20, EMA50, ATR14, ADX14, RSI14, VWAP
  → Sets: PDH, PDL, PDO, PDC (Previous Day levels)
  → Stores DailyData in SQL + Redis cache
```

### Live Trading (9:15 AM - 3:30 PM IST)

```
AngelOneWebSocketService (BackgroundService)
  → Connects to: wss://smartapisocket.angelone.in/smart-stream
  → Binary protocol: parses tick data (LTP in paise → rupees)
  → Broadcasts tick to dashboard via SignalR
  → Builds candles: 1min, 5min, 15min simultaneously
  → On 15-min candle close:
      → Stores candle in SQL Server
      → Loads last 50 candles + DailyData + MarketContext
      → Runs SignalEngine (15 setups evaluated)
      → ProbabilityEngine scores and ranks
      → Best signal broadcast to dashboard
```

---

## API Endpoints

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/signal/latest/{symbol}` | Get best current signal |
| GET | `/api/signal/active/{symbol}` | Get all active signals |
| POST | `/api/signal/generate-dummy` | Generate test signal |
| GET | `/api/data/candles/{symbol}?timeframe=FifteenMinute&count=50` | Get candles |
| GET | `/api/data/daily/{symbol}` | Get daily data |
| GET | `/api/data/context/{symbol}` | Get market context |
| GET | `/api/trade/{symbol}` | Get trades |
| GET | `/api/trade/open/{symbol}` | Get open trades |
| POST | `/api/trade` | Create trade |
| PUT | `/api/trade/{id}` | Update/close trade |
| GET | `/api/performance/today/{symbol}` | Today's P&L |
| GET | `/api/performance/accuracy` | All setup accuracies |
| GET | `/api/regime/{symbol}` | Current market regime |
| GET | `/api/setup` | All setup definitions |

---

## Trading Setups

15 proprietary setups evaluated in real-time:

| # | Setup | Time | Win Rate | Best Regime |
|---|-------|------|----------|-------------|
| 1 | Opening Range Breakout | 9:30-9:45 | 65% | Choppy/HighVol |
| 2 | Gap Fill Scalp | 9:30-10:00 | 70% | Any |
| 3 | 9:30 Rejection Wick | 9:30-9:45 | 68% | Choppy |
| 4 | 10:00 AM Breakout | 10:15-11:00 | 58% | Trending |
| 5 | 20 EMA Pullback | Morning | 70% | Trending |
| 6 | VWAP Reclaim | 9:30-10:00 | 78% | HighVol |
| 7 | Trend Day Breakout | 10:00-11:30 | 72% | Trending |
| 8 | Lunch Break Range | 13:15-14:00 | 62% | Choppy |
| 9 | 2:00 PM Reversal | 14:00-14:15 | 68% | Choppy |
| 10 | Closing Momentum | 14:30-14:35 | 60% | Any |
| 11 | Expiry Breakout | Expiry days | 68% | HighVol |
| 12 | Expiry Pin | Monthly expiry | 72% | HighVol |
| 13 | Oversold Gap Recovery | 9:30-9:45 | 87% | HighVol |
| 14 | Weekly Pivot Trap | Any | 84% | Choppy |
| 15 | Monthly Expiry Pin | Monthly expiry | 81% | HighVol |

---

## Background Jobs

Managed by Hangfire. Dashboard at `/hangfire`.

| Job | Schedule | Purpose |
|-----|----------|---------|
| `daily-data-fetcher` | 8:45 AM IST (Mon-Fri) | Calculate indicators |
| `trade-monitor` | Every minute (market hours) | Check SL/T1/T2 hits |
| `regime-calculator` | Last day of month | Update market regime |
| `candle-backfill` | 8:30 AM IST (Mon-Fri) | Fetch missing candles |
| `totp-refresh` | Every 5 min (market hours) | Log TOTP status |

---

## Docker Setup

```bash
cd docker
docker-compose up -d
```

Services:
- **trading-sql** — SQL Server 2022 on port 1433
- **trading-redis** — Redis 7 on port 6379
- **trading-api** — API on port 5000
- **trading-hangfire** — Background job worker on port 6000

---

## Design Patterns

### Repository + Unit of Work + Specification

```csharp
// All repository access goes through IUnitOfWork (single entry point)
var candles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync("NIFTY", TimeFrame.FifteenMinute, 50);
var trades = await _unitOfWork.TradeJournalRepository.GetOpenTradesAsync("NIFTY");
await _unitOfWork.SaveChangesAsync();

// Generic repository for simple CRUD
var entity = await _unitOfWork.Repository<Symbol>().GetByIdAsync(1);

// Specification pattern for complex queries
public class ActiveSignalsSpec : BaseSpecification<Signal>
{
    public ActiveSignalsSpec(long symbolId)
        : base(s => s.SymbolId == symbolId && !s.IsTaken && s.ExpiresAt > DateTime.UtcNow)
    {
        AddOrderByDescending(s => s.ProbabilityScore);
        ApplyPaging(0, 10);
        ApplyAsNoTracking();
    }
}
var signals = await _unitOfWork.Repository<Signal>().FindAsync(new ActiveSignalsSpec(symbolId));
```

### Event Broadcasting (SignalR)

```csharp
// Server pushes to all clients subscribed to a symbol group
await _eventBroadcaster.BroadcastSignalAsync("NIFTY", signalResult);
await _eventBroadcaster.BroadcastTickAsync("NIFTY", tickData);
await _eventBroadcaster.BroadcastMarketContextAsync(context);
```

### Probability Scoring

```
Final Score = (BaseWinRate × 30%) + (Recent6M × 25%) + (Recent12M × 25%) + (CurrentMonth × 20%)
            + Regime Adjustment (+8 if match, -10 if mismatch)
            + Time Adjustment (+5 if in window, -15 if outside)
```

---

## Symbols

| Symbol | Code | Angel One Token | Lot Size |
|--------|------|-----------------|----------|
| Nifty 50 | NIFTY | 99926000 | 50 |
| Bank Nifty | BANKNIFTY | 99926009 | 25 |
| Sensex | SENSEX | 99926002 | 10 |

---

## Trading Rules (Built into the system)

- Max 4 trades per day
- Stop after 2 consecutive losses
- Book 50% at Target 1
- Trail stop-loss to entry after T1 hit
- Exit if no movement in 30 minutes
- Daily loss limit: 100 points
- Expiry day: close all by 1:30 PM
- Wednesday = aggressive (best historical day)

---

## Logging

Structured logging via Serilog. All logs use named placeholders (never string interpolation):

```csharp
_logger.LogInformation("Signal generated for {Symbol}: {Setup} ({Score}%)", symbol, setup, score);
```

Log output:
- Console (development)
- File: `logs/tradingcompanion-{date}.txt` (rolling daily)

Log levels configured in `appsettings.json` → `Serilog:MinimumLevel`.

---

## License

Private repository. All rights reserved.
