# TradingCompanion Glossary

Quick reference for all terms used in this system.

---

## Market Terms

| Term | Meaning |
|------|---------|
| LTP | Last Traded Price — current price |
| PDC | Previous Day Close — yesterday's closing price |
| PDH/PDL | Previous Day High/Low |
| ATR | Average True Range — 14-day volatility measure |
| ADX | Average Directional Index — trend strength (>25 = strong trend) |
| VIX | India VIX — fear/volatility index |
| EMA20 | 20-period Exponential Moving Average |

---

## Day Types

| Type | Meaning | What Works |
|------|---------|-----------|
| TrendDay | Strong directional move expected | Breakouts, pullbacks |
| RangeDay | Sideways/choppy | Compression, fade extremes |
| VolatileEventDay | High volatility (expiry, news) | Wide SL, quick exits |
| LowVolatilityDay | Very quiet, low range | Minimal trading |

---

## Engine Terms

| Term | Meaning |
|------|---------|
| Compression | Price trapped in tight range after a move |
| Armed | Compression confirmed — breakout imminent |
| Radar Score | 0-85 scale: 0=quiet, 25=mild, 55=warm, 85=imminent |
| Dead Zone | 10:45-12:45 PM — low liquidity, engine blocks signals |
| HasFired | Dedup flag — prevents same signal firing twice |
| Cooldown | 15-min wait after a trade closes before next signal |

---

## Signal Terms

| Term | Meaning |
|------|---------|
| BUY CALL | Bullish signal — price expected to go up |
| BUY PUT | Bearish signal — price expected to go down |
| SL | Stop Loss — exit if trade goes wrong |
| T1 | Target 1 — first profit target |
| R:R | Risk-Reward ratio (target / risk) |
| Grade | Signal quality: A+ (best) → D (worst) |

---

## Infrastructure Terms

| Term | Meaning |
|------|---------|
| SignalR | Real-time WebSocket communication (server → dashboard) |
| SignalHub | Server endpoint that sends live data to browser |
| Angel One SmartAPI | Broker API for market data (WebSocket + REST) |
| Hangfire | Background job scheduler (daily data fetch, trade monitor) |
| DailyData | Pre-calculated daily indicators stored in DB |
| CandleBuilder | Builds OHLCV candles from raw tick data |

---

## Dashboard Elements

| Element | What It Shows |
|---------|--------------|
| Day Type bar | Today's classification + confidence % |
| Compression bar | None / Compressing (70%) / Armed (100%) |
| Movement Radar | Score 0-85 with direction hint |
| Active Setups | Which setups can fire today |
| Status | Ready / Cooldown / Done (3/3) |
| Indicators | ATR, VIX, ADX, RSI for current symbol |
