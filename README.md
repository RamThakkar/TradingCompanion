# TradingCompanion

Real-time market dashboard for Indian index derivatives (NIFTY, BANKNIFTY, SENSEX). Live at **https://sanra.click**

---

## What It Does

- **Day Type Classification** — Trend / Range / Volatile-Event / Low-Volatility (classified at 9:45 AM)
- **Compression Detection** — Detects price compression (tight range after a move), arms breakout alerts
- **Movement Radar** — 0-85 score showing how close a big move is (Imminent / Warm / Normal)
- **Live Price + Change** — Real-time index price with change from previous close
- **Indicators** — ATR, ADX, RSI, VIX displayed per symbol

---

## Tech Stack

| Layer | Technology |
|-------|-----------|
| Backend | .NET 10, C# |
| Database | SQL Server 2022 |
| Cache | Redis 7 |
| Real-time | SignalR (WebSocket) |
| Market Data | Angel One SmartAPI (WebSocket v2 + REST) |
| Infrastructure | AWS EC2 (t3.medium), Docker Compose |
| Domain | sanra.click (Route 53 + Nginx + Let's Encrypt) |

---

## Architecture

```
Angel One WebSocket → AngelOneWebSocketService (ticks)
                          ↓
                    CandleBuilder (1m/5m/15m/Daily)
                          ↓
                    SpecSignalEngine (5-min candle close)
                          ├── Day Classification
                          ├── Compression Detection
                          ├── Signal Generation (4 setups)
                          └── Broadcast via SignalR → Dashboard
```

---

## Active Setups (Signal Generation)

| Setup | Win Rate (backtest) | Status |
|-------|-------------------|--------|
| Compression Breakout | 49% / +462 pts | Active |
| Trend Pullback | 50% / +533 pts | Active |
| Gap-and-Go | 67% / +432 pts | Active |
| Breakout Retest | Monitoring | Active |

**Disabled:** ORB (25% WR), VWAP (39% WR), Momentum Burst (26% WR)

---

## Dashboard Features

- **Per-symbol tabs** (NIFTY / BANKNIFTY / SENSEX)
- **Engine State Bar** — Day Type, Compression %, Active Setups, Status
- **Movement Radar** — Pre-move alert with direction hint
- **Today's P&L** — Wins/Losses/Net from closed trades
- **Indicators** — ATR, VIX, ADX, RSI
- **Signals** — Entry, SL, Target with grade (A+/A/B)

---

## Key Rules

- Max 3 signals/day per symbol (only if quality setup)
- 15-minute cooldown after each trade closes
- Auto-close all trades at 3:15 PM IST
- Compression armed for max 30 minutes (re-evaluates if no breakout)
- After market close (3:30 PM), dashboard resets compression/radar

---

## Local Development

```bash
# Prerequisites: .NET 10 SDK, Docker, SQL Server, Redis

# Clone and run
git clone https://github.com/RamThakkar/TradingCompanion.git
cd TradingCompanion
dotnet restore
dotnet run --project src/TradingCompanion.API
```

---

## Production Deployment

```bash
cd docker
docker compose up -d --build
```

See `docs/DEPLOYMENT_GUIDE.md` for full AWS setup instructions.

---

## Project Structure

```
src/
  TradingCompanion.API/          # Web API + SignalR Hub + Dashboard (index.html)
  TradingCompanion.Core/         # Engine (SpecSignalEngine, Compression, DayClassification)
  TradingCompanion.Infrastructure/ # Angel One integration, Hangfire jobs, EF Core
  TradingCompanion.Domain/       # Entities, Enums, Interfaces
  TradingCompanion.Application/  # DTOs, Mappings
docker/                          # Docker Compose configuration
docs/                            # Deployment guide, Post-market notebook
```
