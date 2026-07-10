# TradingCompanion

Professional trading signal generation platform for Indian index derivatives (Nifty 50, Bank Nifty, Sensex). Evaluates **23 active trading setups** across multiple timeframes using a 3-layer confirmation system (Daily Bias → 1-Hour Structure → Entry Timeframe), dynamic support/resistance with touch-count strength scoring, Fibonacci retracement confluence, and ATR-based position sizing. Signals are graded A+ through D — only Grade B+ or above is broadcast to the dashboard. The system runs a self-learning loop where trade outcomes update setup accuracy scores, continuously improving probability estimates.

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
- [Signal Pipeline](#signal-pipeline)
- [Trading Setups](#trading-setups)
- [Multi-Timeframe Logic](#multi-timeframe-logic)
- [Support & Resistance](#support--resistance)
- [Signal Quality Grading](#signal-quality-grading)
- [API Endpoints](#api-endpoints)
- [Background Jobs](#background-jobs)
- [Docker Setup](#docker-setup)
- [Design Patterns](#design-patterns)
- [Trading Rules](#trading-rules)
- [Symbols](#symbols)

---


## Architecture

Clean Architecture with 6 layers + reusable BuildingBlocks:

```
┌─────────────────────────────────────────────────────────────────────────────┐
│  PRESENTATION                                                               │
│  API Controllers │ SignalR Hub │ Static Dashboard │ Swagger                  │
│  Middleware: ExceptionHandler │ RequestLogging │ CorrelationIDs              │
├─────────────────────────────────────────────────────────────────────────────┤
│  APPLICATION                                                                │
│  AutoMapper Profiles │ DTOs │ FluentValidation                              │
├─────────────────────────────────────────────────────────────────────────────┤
│  CORE (Business Logic — Heart of the System)                                │
│  SignalEngine │ 23 Setups │ ProbabilityEngine │ SignalQualityGrader          │
│  MultiTimeframeAnalyzer │ SupportResistanceEngine │ CrashDetectionEngine    │
│  RegimeCalculator │ TechnicalIndicatorService │ BacktestEngine              │
│  ScalpPatternAnalyzer │ ThreeTierConfirmationEngine                         │
├─────────────────────────────────────────────────────────────────────────────┤
│  INFRASTRUCTURE                                                             │
│  Angel One (REST + WebSocket v2 Binary) │ EF Core │ Redis │ Hangfire Jobs   │
│  MultiTimeframeCandleBuilder │ Migrations │ SeedData                        │
├─────────────────────────────────────────────────────────────────────────────┤
│  DOMAIN (Zero Dependencies)                                                 │
│  Entities │ Enums (27 SetupTypes, 6 Regimes) │ Interfaces │ Value Objects   │
├─────────────────────────────────────────────────────────────────────────────┤
│  BUILDING BLOCKS (Reusable Library)                                         │
│  Guards │ Pagination │ Extensions │ Exceptions │ ApiResponse │ BaseEntity    │
└─────────────────────────────────────────────────────────────────────────────┘
```

**End-to-End Data Flow:**

```
Angel One WebSocket v2 (binary ticks, paise → rupees)
    → Redis cache (price:{symbol})
    → SignalR broadcast (live price to dashboard)
    → MultiTimeframeCandleBuilder (1min, 5min, 15min simultaneously)
    │
    ├── 9:15-10:30 AM: On 5-min candle close →
    │       Load 50 candles + DailyData + MarketContext
    │       → Multi-Timeframe Analysis (Daily + 1H)
    │       → Support/Resistance levels
    │       → SignalEngine (23 setups evaluated)
    │       → SignalQualityGrader (A+/A/B/C/D)
    │       → Only Grade B+ broadcast via SignalR
    │
    └── 10:30 AM+: On 15-min candle close →
            Same pipeline as above (different active setups)
```

---


## Tech Stack

| Component | Technology | Version | Purpose |
|-----------|-----------|---------|---------|
| Runtime | .NET | 10.0 | Core platform |
| Framework | ASP.NET Core | 10.0 | Web API + SignalR |
| ORM | Entity Framework Core | 10.0 | Database access |
| Database | SQL Server | 2022 | Primary data store |
| Cache | Redis | 7.0+ | Real-time state + signal cache |
| Background Jobs | Hangfire | 1.8.23 | Scheduled + recurring jobs |
| Real-Time | SignalR | 10.0 | WebSocket push to dashboard |
| Market Data | Angel One SmartAPI | v1 | REST + WebSocket v2 (binary) |
| Mapping | AutoMapper | Latest | Entity ↔ DTO transformations |
| Validation | FluentValidation | Latest | Request validation pipeline |
| Logging | Serilog (Console + File) | 9.0 | Structured logging |
| Auth (TOTP) | Otp.NET | 1.4.1 | Angel One 2FA generation |
| Containerization | Docker Compose | 3.x | Multi-service orchestration |

---


## Project Structure

```
TradingCompanion/
├── src/
│   ├── TradingCompanion.API/                  # ASP.NET Core Web API
│   │   ├── Controllers/
│   │   │   ├── BacktestController.cs          # /api/backtest/run, /api/backtest/analyze-scalp
│   │   │   ├── DataController.cs             # Candles, daily data, VIX, market context
│   │   │   ├── PerformanceController.cs      # P&L metrics, setup accuracy
│   │   │   ├── RegimeController.cs           # Market regime detection
│   │   │   ├── SetupController.cs            # Setup definitions + historical stats
│   │   │   ├── SignalController.cs           # Signal generation + crash alerts
│   │   │   └── TradeController.cs            # Trade journal CRUD
│   │   ├── DTOs/
│   │   │   ├── Requests/                     # API request models
│   │   │   └── Validators/                   # FluentValidation rules
│   │   ├── Hubs/
│   │   │   └── SignalHub.cs                  # SignalR hub (real-time signals)
│   │   ├── Middleware/
│   │   │   ├── ExceptionHandlingMiddleware.cs # Global exception → ApiResponse
│   │   │   ├── RequestLoggingMiddleware.cs    # Correlation IDs + structured logging
│   │   │   └── ApiKeyAuthMiddleware.cs        # API key authentication
│   │   ├── Services/
│   │   │   └── SignalRService.cs             # IEventBroadcaster implementation
│   │   ├── wwwroot/index.html                # Live trading dashboard
│   │   └── Program.cs                        # DI, middleware pipeline, job scheduling
│   │
│   ├── TradingCompanion.Core/                # Business Logic (HEART of system)
│   │   ├── Engine/
│   │   │   ├── SignalEngine.cs               # Orchestrates all 23 setups
│   │   │   ├── ProbabilityEngine.cs          # Weighted scoring (30/25/25/20)
│   │   │   ├── CrashDetectionEngine.cs      # 5-condition crash detector
│   │   │   ├── RegimeCalculator.cs           # Market personality (6 regimes)
│   │   │   ├── TechnicalIndicatorService.cs  # EMA, ATR, ADX, RSI, VWAP, Fibonacci
│   │   │   ├── ThreeTierConfirmationEngine.cs # Anti-fakeout filter
│   │   │   ├── PerformanceService.cs         # P&L tracking + metrics
│   │   │   └── MarketStructure/
│   │   │       ├── MultiTimeframeAnalyzer.cs # Daily bias + 1H structure
│   │   │       ├── SupportResistanceEngine.cs # Dynamic S/R with touch-count
│   │   │       └── SignalQualityGrader.cs    # A+/A/B/C/D grading + filters
│   │   ├── Setups/
│   │   │   ├── SetupBase.cs                  # Abstract base (shared filters + ATR levels)
│   │   │   ├── MorningScalps/               # Setup 1, 2, 3
│   │   │   ├── MorningTrend/                # Setup 4, 5, 6, 7
│   │   │   ├── SecondHalf/                  # Setup 8, 9, 10
│   │   │   ├── ExpiryDay/                   # Setup 11, 12
│   │   │   └── PremiumAlpha/                # Setup 13-15, 20, 21, 23
│   │   └── Backtesting/
│   │       ├── BacktestEngine.cs             # Historical simulation engine
│   │       └── ScalpPatternAnalyzer.cs       # Volatility squeeze breakout detection
│   │
│   ├── TradingCompanion.Domain/              # Entities + Interfaces (ZERO deps)
│   │   ├── Entities/                         # Candle, Signal, TradeJournal, DailyData, Symbol
│   │   ├── Enums/                            # SetupType(27), MarketRegime(6), TimeFrame, etc.
│   │   ├── Interfaces/
│   │   │   ├── Repositories/                # IRepository<T>, IUnitOfWork
│   │   │   └── Services/                    # ISignalEngine, IAngelOneService, MarketContext
│   │   └── Models/                           # SignalResult, SignalEvaluation, etc.
│   │
│   ├── TradingCompanion.Infrastructure/      # External Concerns
│   │   ├── Cache/                            # RedisCacheService
│   │   ├── Data/
│   │   │   ├── Context/                     # ApplicationDbContext (EF Core)
│   │   │   ├── Repositories/               # GenericRepository + entity-specific repos
│   │   │   ├── UnitOfWork/                 # UnitOfWork pattern
│   │   │   └── SeedData/                   # DatabaseSeeder (symbols + accuracies)
│   │   ├── External/
│   │   │   ├── AngelOne/
│   │   │   │   ├── AngelOneAuthService.cs   # TOTP generation + session management
│   │   │   │   ├── AngelOneHistoricalService.cs # REST historical data fetch
│   │   │   │   └── AngelOneWebSocketService.cs  # Binary tick parsing + candle building
│   │   │   └── Hangfire/
│   │   │       ├── HangfireConfig.cs        # Hangfire SQL storage + job registration
│   │   │       └── Jobs/                    # DailyDataFetcher, TradeMonitor, etc.
│   │   └── Migrations/                      # EF Core migrations
│   │
│   ├── TradingCompanion.Application/         # DTOs + AutoMapper + Validators
│   │   ├── DTOs/                            # CandleDto, SignalDto, TradeDto, etc.
│   │   ├── Mappings/                        # AutoMapper profiles
│   │   └── DependencyInjection/             # Service registration
│   │
│   └── TradingCompanion.BuildingBlocks/      # Reusable Cross-Cutting Library
│       ├── Common/                           # BaseEntity (audit fields)
│       ├── Guards/                           # Guard clauses (null, range, etc.)
│       ├── Pagination/                       # PagedList<T>, PagingParams
│       ├── Extensions/                       # DateTime, Enumerable, String extensions
│       ├── Exceptions/                       # AppException, NotFoundException, etc.
│       └── Responses/                        # ApiResponse<T>, ApiResponseFactory
│
├── tests/
│   ├── TradingCompanion.UnitTests/
│   └── TradingCompanion.IntegrationTests/
│
├── docker/
│   ├── Dockerfile                            # Multi-stage .NET build
│   ├── docker-compose.yml                    # SQL Server + Redis + API
│   └── .env.example                          # Environment variable template
│
├── TradingCompanion.slnx                     # Solution file
├── Directory.Build.props                     # Shared MSBuild properties
├── global.json                               # .NET SDK version pinning
├── ENGINE.md                                 # Detailed engine documentation
└── SYSTEM_UPGRADE_PLAN.md                    # Multi-timeframe upgrade roadmap
```

---


## Prerequisites

| Requirement | Version | Purpose |
|-------------|---------|---------|
| .NET SDK | 10.0+ | Build and run the application |
| SQL Server | 2022 (Express/LocalDB/Docker) | Primary database |
| Redis | 7.0+ | Real-time cache + signal state |
| Angel One Account | SmartAPI enabled | Market data source (REST + WebSocket) |

**Angel One Setup:**

1. Open Angel One demat account
2. Enable SmartAPI at [smartapi.angelone.in](https://smartapi.angelone.in)
3. Generate API Key from the SmartAPI dashboard
4. Set up TOTP (Google Authenticator) and note the base32 secret key

---

## Local Setup

### 1. Clone the repository

```bash
git clone https://github.com/RamThakkar/TradingCompanion.git
cd TradingCompanion
```

### 2. Install .NET 10 SDK

```bash
# Download from: https://dotnet.microsoft.com/download/dotnet/10.0
dotnet --version  # Should show 10.x.x
```

### 3. Install SQL Server

**Option A: Docker (recommended, any OS)**
```bash
docker run -e "ACCEPT_EULA=Y" -e "SA_PASSWORD=YourStrong@Password" \
  -p 1433:1433 --name trading-sql \
  -d mcr.microsoft.com/mssql/server:2022-latest
```

**Option B: SQL Server Express (Windows)**
```bash
# Download from https://www.microsoft.com/en-us/sql-server/sql-server-downloads
# Install with default instance: .\SQLExpress
```

### 4. Install Redis

```bash
docker run -p 6379:6379 --name trading-redis -d redis:7-alpine
```

### 5. Restore NuGet packages

```bash
dotnet restore
```

### 6. Configure credentials

Create `src/TradingCompanion.API/appsettings.Development.json`:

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
    "TOTPSecret": "YOUR_TOTP_SECRET",
    "APIKey": "YOUR_API_KEY",
    "FeedToken": ""
  }
}
```

> This file is `.gitignore`d and will NOT be committed.

### 7. Apply database migrations

```bash
dotnet ef database update \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API
```

### 8. Run

```bash
dotnet run --project src/TradingCompanion.API
```

**Access points:**
| URL | Description |
|-----|-------------|
| `http://localhost:5000/index.html` | Live trading dashboard |
| `http://localhost:5000/swagger` | Swagger API explorer |
| `http://localhost:5000/hangfire` | Background jobs dashboard |
| `http://localhost:5000/health` | Health check endpoint |

---


## Database Migrations

### Create a new migration

```bash
dotnet ef migrations add <MigrationName> \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API \
  --output-dir Migrations
```

### Apply migrations

```bash
dotnet ef database update \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API
```

### Remove last migration (if not applied)

```bash
dotnet ef migrations remove \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API
```

### Generate SQL script (production)

```bash
dotnet ef migrations script \
  --project src/TradingCompanion.Infrastructure \
  --startup-project src/TradingCompanion.API \
  --output migrations.sql --idempotent
```

> The app auto-applies pending migrations on startup in Development. Use the SQL script for Production.

---

## Configuration

| Section | Key | Purpose |
|---------|-----|---------|
| `ConnectionStrings` | `DefaultConnection` | SQL Server connection string |
| `Redis` | `ConnectionString` | Redis connection (host:port) |
| `AngelOne` | `ClientCode` | Angel One client ID |
| `AngelOne` | `ClientPIN` | Trading PIN |
| `AngelOne` | `TOTPSecret` | Base32 TOTP secret for 2FA |
| `AngelOne` | `APIKey` | SmartAPI key |
| `AngelOne` | `FeedToken` | WebSocket feed token (auto-generated) |
| `ApiKey` | — | API authentication key for external clients |
| `Serilog` | — | Log levels, sinks (Console + rolling file) |

---

## Running the Application

### Development (with hot-reload)

```bash
dotnet watch run --project src/TradingCompanion.API
```

### Standard

```bash
dotnet run --project src/TradingCompanion.API
```

### Docker (full stack)

```bash
cd docker
cp .env.example .env   # Edit with your credentials
docker-compose up -d
```

On startup the app will:
1. Apply pending EF Core migrations
2. Seed the database (3 symbols + setup accuracy baselines)
3. Connect to Angel One WebSocket
4. Begin receiving live ticks during market hours (9:15 AM - 3:30 PM IST)
5. Schedule all Hangfire recurring jobs

---


## Signal Pipeline

The 6-step flow that runs on every qualifying candle close:

```
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 1: DATA COLLECTION                                            │
│                                                                     │
│  • Last 50 candles (5-min morning / 15-min afternoon)               │
│  • DailyData: EMA20, ATR14, ADX14, RSI14, VWAP, PDH/PDL/PDO/PDC   │
│  • MarketContext: Regime, VIX, IsExpiry, TradesToday, ADX           │
└──────────────────────────────────┬──────────────────────────────────┘
                                   ▼
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 2: MULTI-TIMEFRAME ANALYSIS                                   │
│                                                                     │
│  Layer 1 — Daily Bias: Price vs Daily EMA20                         │
│    • Above +0.5% → BULLISH  • Below -0.5% → BEARISH  • Else NEUTRAL│
│                                                                     │
│  Layer 2 — 1-Hour Structure: Last 3-4 hourly candles                │
│    • HH + HL → UPTREND  • LH + LL → DOWNTREND  • Else RANGE       │
│                                                                     │
│  Layer 3 — Entry Timeframe: Setup-specific pattern matching         │
└──────────────────────────────────┬──────────────────────────────────┘
                                   ▼
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 3: SETUP EVALUATION (23 setups, priority-ordered)             │
│                                                                     │
│  Pre-checks: Time window ✓ Day match ✓ ADX > 18 ✓ Regime ✓         │
│  Each triggered setup produces: Entry, SL, T1, T2, Confidence       │
│  Fibonacci retracement check (golden ratio = +8% boost)             │
└──────────────────────────────────┬──────────────────────────────────┘
                                   ▼
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 4: PROBABILITY SCORING (Self-Learning)                        │
│                                                                     │
│  FinalScore = (BaseWinRate × 30%)                                   │
│             + (Last6M_WinRate × 25%)                                │
│             + (Last12M_WinRate × 25%)                               │
│             + (CurrentMonth_WinRate × 20%)                          │
│             + RegimeAdj (+8 match / -10 mismatch)                   │
│             + TimeAdj (+5 in window / -15 outside)                  │
│             + SampleAdj (+2 if >100 signals / -5 if <20)            │
└──────────────────────────────────┬──────────────────────────────────┘
                                   ▼
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 5: SIGNAL QUALITY GRADING                                     │
│                                                                     │
│  Inputs: MTF alignment, S/R confluence, Fib level, filters          │
│  Adjustments: +10 fully aligned, -15 conflicting, +4-10 S/R boost  │
│  Filters: Lunch zone, Expiry day, Max 4 trades/day                  │
│  Output: Grade A+/A/B/C/D — Only B+ broadcast to dashboard         │
└──────────────────────────────────┬──────────────────────────────────┘
                                   ▼
┌─────────────────────────────────────────────────────────────────────┐
│  STEP 6: BROADCAST + PERSIST                                        │
│                                                                     │
│  • Best signal saved to SQL Server (permanent performance record)   │
│  • All signals cached in Redis (15-min TTL)                         │
│  • Best signal broadcast via SignalR to dashboard                   │
│  • Crash alerts broadcast immediately (bypass grading)              │
└─────────────────────────────────────────────────────────────────────┘
```

---


## Trading Setups

23 active setups evaluated in real-time, organized by trading session:

### Morning Scalps (9:15 - 10:30 AM, 5-min candles)

| # | Setup | Time Window | Win Rate | Best Regime | Description |
|---|-------|-------------|----------|-------------|-------------|
| 1 | Opening Range Breakout | 9:30 - 9:45 | 65% | Choppy/HighVol | Break above/below first 15-min range |
| 2 | Gap Fill Scalp | 9:30 - 10:00 | 70% | Any | Gap-down recovery > 50% |
| 3 | 9:30 Rejection Wick | 9:30 - 9:45 | 68% | Choppy | Long wick rejection at key level |
| 6 | VWAP Reclaim | 9:30 - 10:00 | 78% | HighVol | Gap down + reclaim PDO with strong candle |
| 20 | PDH Liquidity Grab | 9:30 - 11:30 | 67% | Choppy/HighVol | Trap above PDH, reversal below |
| 21 | PDL Liquidity Grab | 9:30 - 11:30 | 65% | Choppy/HighVol | Trap below PDL, reversal above |

### Morning Trend (10:30 AM+, 15-min candles)

| # | Setup | Time Window | Win Rate | Best Regime | Description |
|---|-------|-------------|----------|-------------|-------------|
| 4 | 10:00 AM Breakout | 10:15 - 11:00 | 58% | Trending | Post-opening-range breakout |
| 5 | 20 EMA Pullback | Morning | 70% | Trending | Trend pullback to EMA20 bounce |
| 7 | Trend Day Breakout | 10:00 - 11:30 | 72% | Trending | Sustained HH/HL or LH/LL continuation |

### Second Half (1:00 - 3:15 PM, 15-min candles)

| # | Setup | Time Window | Win Rate | Best Regime | Description |
|---|-------|-------------|----------|-------------|-------------|
| 8 | Lunch Break Range | 13:15 - 14:00 | 62% | Choppy | Consolidation breakout after lunch |
| 9 | 2:00 PM Reversal | 14:00 - 14:15 | 68% | Choppy | Mean-reversion at stretched price |
| 10 | Closing Momentum | 14:30 - 14:35 | 60% | Any | Ride momentum into close |
| 23 | Inside Bar Explosion | 9:45 - 14:30 | 68% | Trending/Choppy | Compression breakout from mother bar |

### Expiry Day (Thursdays)

| # | Setup | Time Window | Win Rate | Best Regime | Description |
|---|-------|-------------|----------|-------------|-------------|
| 11 | Expiry Breakout | Expiry days | 68% | HighVol | Range compression → breakout |
| 12 | Expiry Pin | Monthly expiry | 72% | HighVol | Pinbar at weekly support |

### Premium Alpha (Rare, Highest Win Rates)

| # | Setup | Time Window | Win Rate | Best Regime | Description |
|---|-------|-------------|----------|-------------|-------------|
| 13 | Oversold Gap Recovery | 9:30 - 9:45 | **87%** | HighVol | Oversold + gap down + recovery |
| 14 | Weekly Pivot Trap | Any | **84%** | Choppy | Trap at weekly pivot, sharp reversal |
| 15 | Monthly Expiry Pin | Monthly expiry | **81%** | HighVol | Pinbar at key level on monthly expiry |

---


## Multi-Timeframe Logic

The system adapts to your actual trading workflow — faster timeframes in the volatile opening, slower after the initial rush settles.

### Timeframe Selection

| Session | Time | Candle TF | Trigger | Active Setups |
|---------|------|-----------|---------|---------------|
| Morning Opening | 9:15 - 10:30 AM | 5-min | Every 5-min close | 1, 2, 3, 6, 20, 21 |
| Main Session | 10:30 AM - 3:15 PM | 15-min | Every 15-min close | 4, 5, 7, 8, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 23, 24, 27 |

### Additional Setups (Since v2)

| # | Name | Type | Win Rate |
|---|------|------|----------|
| 16 | ADX Breakout | New trend detection (ADX crosses 25 from below) | ~65% |
| 17 | ATR Spike Scalp | Volatility squeeze → explosion | ~62% |
| 18 | RSI Divergence | Price vs momentum divergence (reversal) | ~68% |
| 19 | Momentum Flow | Early flow detection (Mode A: 1st candle, Mode B: 2nd candle) | ~64% |
| 24 | Engulfing Breakout | Classic bullish/bearish engulfing pattern | ~65% |
| 27 | Quarterly Rebalancing | First week of quarter institutional moves | ~70% |

### Risk Management Engine

| Component | Function |
|-----------|----------|
| **PositionSizingService** | Calculates lots from capital (₹5L) + risk% (1%) + SL distance. Reduces to 0.5% after 2 losses. |
| **DailyPnLTracker** | Tracks running P&L. Stops trading at -₹5000 or -200pts or 4 trades. |
| **TrailingStopManager** | Breakeven at +0.5×ATR, trail at +0.8×ATR (distance 0.5×ATR). |
| **PreMoveAlertEngine** | Detects compression/squeeze (5 signals) → flashes warning on dashboard before move. |
| **PreMoveAlertTracker** | Records predictions in DB, verifies after 60 min. Tracks per-signal accuracy over time. |
| **CrashDetectionEngine v2** | ATR-scaled, 30-min cooldown, VIX weighting, melt-up detection. |

### 3-Layer Confirmation

Every signal must pass through all 3 layers before broadcasting:

**Layer 1 — Daily Bias** (calculated once at 9:15 AM):
```
Price > Daily EMA20 (+0.5%) → BULLISH bias → BUY signals get +5%
Price < Daily EMA20 (-0.5%) → BEARISH bias → SELL signals get +5%
Price ≈ Daily EMA20          → NEUTRAL     → No adjustment
Counter-trend signals: -10% penalty (but NOT blocked)
```

**Layer 2 — 1-Hour Structure** (checked before every signal):
```
Last 3 hourly candles: Higher Highs + Higher Lows → UPTREND
Last 3 hourly candles: Lower Highs + Lower Lows  → DOWNTREND
Otherwise → RANGE (high fakeout risk)

Signal aligned with 1H  → Full confidence
Signal against 1H       → -15% penalty
1H is RANGE            → Only allow if R:R > 2:1
```

**Layer 3 — Entry Timeframe** (setup-specific):
```
Setup conditions met + Strong candle (body > 40% ATR) + Direction confirmed
FINAL CONFIDENCE = Setup Base + Fib Boost + Daily Alignment + 1H Alignment + Volume
```

### Alignment Scoring

| Alignment | Adjustment | Meaning |
|-----------|-----------|---------|
| Fully aligned (Daily + 1H + Entry) | +10% | All timeframes agree — high conviction |
| Partial (1 TF aligns, 1 neutral) | +5% | Reasonable setup |
| Neutral (no clear direction) | 0% | Trade on setup merit alone |
| Conflicting (both TFs oppose signal) | -15% | Counter-trend — reduce size |

---


## Support & Resistance

Dynamic S/R levels calculated from historical price data with touch-count strength scoring.

### Algorithm

1. **Pivot Point Detection** — scan candle highs/lows for local extremes (high > 2 neighbors on each side)
2. **Zone Clustering** — group pivots within 0.2% tolerance into single price zones
3. **Touch Counting** — count how many times each zone was tested
4. **Strength Scoring** — `Strength = TouchCount × RecencyWeight`

### Recency Weights

| Last Touch | Weight | Meaning |
|------------|--------|---------|
| < 1 day ago | 3.0× | Very fresh, actively respected |
| 1-3 days | 2.0× | Recent, still relevant |
| 3-7 days | 1.5× | Moderately fresh |
| 7-14 days | 1.0× | Standard |
| > 14 days | 0.5× | Stale, less reliable |

### Signal Integration

- **S/R supports signal direction** → Confidence boost (+4 to +10% based on touch count)
- **Signal target blocked by S/R** → Confidence penalty (-8%) + warning in reason
- Top 10 strongest levels tracked per symbol (minimum 2 touches to qualify)

### Fibonacci Retracement

Calculated from previous day's range (PDH - PDL):
- **61.8% (Golden Ratio)** → +8% confidence boost
- **50%** → +5% confidence boost
- **38.2%** → +3% confidence boost
- Entry near a Fib level = additional confluence confirmation

---


## Signal Quality Grading

The SignalQualityGrader is the **final gate** before broadcast. Every signal receives a grade:

| Grade | Confidence | Action | Broadcast? |
|-------|-----------|--------|------------|
| **A+** | 80 - 100% | Take full position size, all TFs aligned | Yes |
| **A** | 70 - 80% | Take trade, strong signal | Yes |
| **B** | 60 - 70% | Take reduced size, one concern present | Yes |
| **C** | 50 - 60% | Only if R:R > 2.5:1, very small size | No |
| **D** | < 50% | Skip — not recommended | No |

**Only Grade B or above is broadcast to the dashboard.**

### Grading Factors

| Factor | Impact | Description |
|--------|--------|-------------|
| MTF Alignment | +10 to -15% | All 3 timeframes agree → boost; conflicting → penalty |
| S/R Confluence | +4 to +10% | Near a 2-4+ touch support/resistance level |
| S/R Blocking | -8% | Target path blocked by strong S/R |
| Fibonacci Level | +3 to +8% | Entry near 38.2%, 50%, or 61.8% retracement |
| Lunch Zone | Filter | Rejected if R:R < 2:1 OR ADX < 25 |
| Expiry After 1:30 PM | Filter | Rejected unless score ≥ 75 AND R:R > 2.5 AND ADX > 30 |
| Max Trades | Filter | Rejected if 4 trades already taken today |

### Dashboard Output Example

```
A+ BUY CALL 24,400 | SL: 24,365 | T1: 24,452 | T2: 24,487
Reason: VWAP Reclaim + Fib 61.8% + 3TF aligned
```

---


## API Endpoints

### Signals

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/signal/latest/{symbol}` | Best current signal for a symbol |
| GET | `/api/signal/active/{symbol}` | All active (non-expired) signals |
| GET | `/api/signal/crash/{symbol}` | Latest crash/breakdown alert |
| POST | `/api/signal/generate-dummy` | Generate test signal (dev only) |

### Market Data

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/data/candles/{symbol}?timeframe=FifteenMinute&count=50` | Historical candles |
| GET | `/api/data/daily/{symbol}` | Daily technical data (EMA, ATR, ADX, RSI, VWAP) |
| GET | `/api/data/vix?days=30` | India VIX history |
| GET | `/api/data/context/{symbol}` | Full market context (regime, indicators, expiry) |

### Trades

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/trade/{symbol}?days=30` | Trade journal for a symbol |
| GET | `/api/trade/open/{symbol}` | Open trades |
| GET | `/api/trade/active/{symbol}` | Currently active trade |
| POST | `/api/trade` | Create trade entry |
| PUT | `/api/trade/{id}` | Update/close trade (SL hit, target hit, manual) |

### Performance

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/performance/today/{symbol}` | Today's P&L |
| GET | `/api/performance/week/{symbol}` | Weekly P&L |
| GET | `/api/performance/month/{symbol}` | Monthly P&L |
| GET | `/api/performance/history/{symbol}?days=30` | Performance history |
| GET | `/api/performance/accuracy` | All setup accuracy scores |
| GET | `/api/performance/accuracy/{setupType}?windowMonths=6` | Specific setup accuracy |

### Regime

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/regime/{symbol}` | Current market regime |
| POST | `/api/regime/calculate/{symbol}` | Force regime recalculation |

### Setups

| Method | Path | Description |
|--------|------|-------------|
| GET | `/api/setup` | All setup definitions with base stats |
| GET | `/api/setup/{setupType}` | Setup details + 6M/12M accuracy |

### Backtesting

| Method | Path | Description |
|--------|------|-------------|
| POST | `/api/backtest/run` | Run backtest for a symbol (`{ symbol, daysBack }`) |
| POST | `/api/backtest/run-all` | Run backtest for all 3 symbols |
| POST | `/api/backtest/analyze-scalp` | Volatility squeeze breakout pattern analysis |

---


## Background Jobs

Managed by Hangfire. Dashboard at `/hangfire`.

| Job | Schedule (UTC) | IST Equivalent | Purpose |
|-----|---------------|----------------|---------|
| `DailyDataFetcherJob` | `45 3 * * 1-5` | 9:15 AM Mon-Fri | Calculate daily indicators (EMA, ATR, ADX, RSI, VWAP, PDH/PDL/PDO/PDC) |
| `TradeMonitorJob` | `* 3-10 * * 1-5` | Every min 9:00-15:30 | Monitor open trades for SL/Target hits |
| `RegimeCalculatorJob` | `0 10 L * *` | 3:30 PM last day of month | Recalculate market regime (monthly scorecard) |
| `CandleBackfillJob` | `0 3 * * 1-5` | 8:30 AM Mon-Fri | Backfill missing historical candles before market open |
| `TOTPRefreshJob` | `*/5 3-10 * * 1-5` | Every 5 min during market | Keep Angel One session alive |
| `SignalGeneratorJob` | On-demand | — | Manual trigger for signal generation |

### Hangfire Configuration

- **SQL Server storage** (same database as main app)
- **5 worker threads** across 4 queues: `default`, `critical`, `data-fetch`, `trade-monitor`
- Dashboard accessible at `/hangfire`

---


## Docker Setup

Full-stack deployment with SQL Server + Redis + API:

```bash
cd docker
cp .env.example .env   # Add your Angel One credentials
docker-compose up -d
```

### Services

| Service | Image | Port | Health Check |
|---------|-------|------|-------------|
| `tc-sqlserver` | `mcr.microsoft.com/mssql/server:2022-latest` | 1433 | SQL query `SELECT 1` |
| `tc-redis` | `redis:7-alpine` | 6379 | `redis-cli ping` |
| `tc-api` | Custom (multi-stage .NET build) | 5000 → 8080 | `curl http://localhost:8080/health` |

### Environment Variables

```env
SA_PASSWORD=Trading@2024#Strong
ANGELONE_CLIENT_CODE=your_client_code
ANGELONE_CLIENT_PIN=your_pin
ANGELONE_TOTP_SECRET=your_totp_secret
ANGELONE_API_KEY=your_api_key
```

### Volumes

| Volume | Purpose |
|--------|---------|
| `sqlserver_data` | Persistent SQL Server data |
| `redis_data` | Redis persistence |
| `app_logs` | Application log files |

### Health Check Configuration

- API waits for both `sqlserver` and `redis` to be healthy before starting
- API health checked every 30s with 15s start period
- SQL Server health checked every 10s with 30s start period

---


## Design Patterns

| Pattern | Where Used | Purpose |
|---------|-----------|---------|
| **Clean Architecture** | Solution-wide | Dependency inversion, testable layers |
| **Repository + Unit of Work** | Infrastructure | Data access abstraction, transactional consistency |
| **Strategy Pattern** | `SetupBase` + 18 implementations | Each setup is a pluggable strategy |
| **Template Method** | `SetupBase.PassesPreChecks()` | Shared pre-filters, override-specific logic |
| **Observer/Event** | `IEventBroadcaster` + SignalR | Decouple signal generation from broadcasting |
| **Builder** | `MultiTimeframeCandleBuilder` | Build candles from raw ticks |
| **Factory** | `ApiResponseFactory` | Consistent API response creation |
| **Decorator** | Middleware pipeline | Exception handling, logging, auth wrap controllers |
| **Singleton** | `SignalRService`, `RedisCacheService` | Single instance for shared state |
| **Background Service** | `AngelOneWebSocketService` | Long-running WebSocket connection as hosted service |
| **Self-Learning Loop** | `ProbabilityEngine` | Trade results → update accuracy → improve scores |

### Key Design Decisions

- **ATR-based SL/Targets**: Scales automatically per symbol (NIFTY ~35 pts, BANKNIFTY ~90 pts, SENSEX ~120 pts)
- **SL checked FIRST in backtest**: If both SL and Target touched in same candle → SL wins (conservative)
- **Grade-based broadcasting**: Reduces noise — dashboard only shows actionable signals
- **Fibonacci enrichment**: Every signal checked against previous-day Fib levels for confluence
- **BuildingBlocks isolation**: Guards, Pagination, Exceptions are reusable across projects

---


## Trading Rules

### Position Limits

| Rule | Value | Rationale |
|------|-------|-----------|
| Max trades per day | **4** | Quality over quantity |
| Max consecutive losses | 2 | Stop trading for 1 hour after 2 losses |
| Cooldown between trades | 30 min | Only after 10:30 AM |
| Max hold time (backtest) | 4 candles (1 hour) | Avoid overnight risk |

### Lunch Zone Filter (11:00 AM - 1:00 PM)

Not blocked — but requires extra confirmation:

| Condition | Requirement | Reason |
|-----------|-------------|--------|
| Risk:Reward | > 2:1 | Small SL, big target compensates for low energy |
| ADX | > 25 | Must have genuine directional movement |
| Both fail? | SKIP | High fakeout probability during lunch |

### Expiry Day Rules (Thursdays)

| Time | Behavior |
|------|----------|
| Before 11:00 AM | Trade normally (morning setups active) |
| 11:00 AM - 1:30 PM | Only if ADX > 30 (strong directional move) |
| After 1:30 PM | Allow 1-2 trades ONLY if: A/A+ grade + R:R > 2.5 + ADX > 30 |

### Monthly Expiry (Last Thursday)

- Setup 11, 12, 15 become active (expiry-specific patterns)
- Watch for pin at max-pain level
- Short covering spikes 1:00 - 2:30 PM are genuine moves

### Crash Detection Engine

Runs every candle close alongside signal generation. Checks 5 conditions:

| # | Condition | Threshold |
|---|-----------|-----------|
| 1 | Range Expansion | Current candle range > 2× average |
| 2 | ADX Spike | ADX > 35 |
| 3 | VWAP Deviation | Price > 3% away from VWAP |
| 4 | Consecutive Red Candles | 2+ strong bearish candles |
| 5 | Support Breakdown | Close below Previous Day Low |

**If 3+ conditions met → CRASH ALERT broadcast immediately.**

Also detects pre-crash patterns:
- **Squeeze**: Price hugging EMA with shrinking range → explosion imminent
- **Institutional Dumping**: Large red candles with tiny wicks → smart money selling

### ATR-Based SL/Target Scaling

```
SL  = Entry ± (ATR14 × 1.0)    → adapts to symbol volatility
T1  = Entry ± (ATR14 × 1.5)    → minimum 1.5:1 R:R
T2  = Entry ± (ATR14 × 2.5)    → stretch target for runners
```

| Symbol | Typical ATR | SL | T1 | T2 |
|--------|------------|-----|-----|-----|
| NIFTY | ~35 pts | 35 | 52 | 87 |
| BANKNIFTY | ~90 pts | 90 | 135 | 225 |
| SENSEX | ~120 pts | 120 | 180 | 300 |

### Self-Learning Loop

```
Trade Completed → Log Result (Win/Loss + R:R)
    → ProbabilityEngine.UpdateSetupAccuracyAsync()
    → Rolling 6M/12M win rates updated
    → Next signal for that setup uses UPDATED scores
    → System gets smarter over time
```

---


## Symbols

| Symbol | Angel One Token | Exchange | Exchange Type | Description |
|--------|----------------|----------|---------------|-------------|
| NIFTY | `99926000` | NSE | 1 | Nifty 50 Index |
| BANKNIFTY | `99926009` | NSE | 1 | Bank Nifty Index |
| SENSEX | `99919000` | BSE | 3 | BSE Sensex Index |

### Angel One SmartAPI Integration

| Component | Protocol | URL | Purpose |
|-----------|----------|-----|---------|
| Authentication | REST | `https://apiconnect.angelone.in/rest/auth/angelbroking/user/v1/loginByPassword` | Login + TOTP |
| Historical Data | REST | `https://apiconnect.angelone.in/rest/secure/angelbroking/historical/v1/getCandleData` | Backfill candles |
| Live Ticks | WebSocket v2 | `wss://smartapisocket.angelone.in/smart-stream` | Binary tick streaming |

### WebSocket v2 Binary Protocol

- **Subscription**: JSON message `{ action: 1, params: { mode: 2, tokenList: [...] } }`
- **Mode 2 (Quote)**: 61+ bytes per tick — LTP, volume, avg price
- **Price format**: Int64 in paise (divide by 100 for rupees)
- **Token format**: `{ exchangeType: 1, tokens: ["99926000"] }`
- **Auth**: Query params — `clientCode`, `feedToken`, `apiKey`

### Data Storage Requirements

| Data Type | Retention | Source |
|-----------|-----------|--------|
| Daily candles | 3 years | Angel One Historical API |
| 15-min candles | 6 months | Angel One + Live WebSocket |
| 5-min candles | 1 month | Live WebSocket |
| Trade journal | Permanent | User input via API |
| Setup accuracy | Rolling 6M/12M | Calculated from trade journal |

---

## Backtesting Module

The BacktestEngine simulates the signal engine against historical candle data with realistic constraints:

- **Intra-candle SL checking**: Uses candle High/Low, not just Close
- **SL-first rule**: If both SL and Target touched in same candle → SL wins (worst-case assumption)
- **Max 4 trades/day** per symbol
- **30-minute cooldown** between trades (after 10:30 AM)
- **Stop after 2 consecutive losses**
- **Max hold**: 4 candles (1 hour) then force-exit at close

### Scalp Pattern Analyzer

The `ScalpPatternAnalyzer` identifies **volatility squeeze breakout** patterns:
- Detects periods of compression (shrinking range, price near EMA)
- Measures the subsequent breakout move
- Reports: win rate, best time of day, average move size
- API: `POST /api/backtest/analyze-scalp`

---

*Built for professional Indian derivatives trading. Not financial advice — always manage your risk.*
