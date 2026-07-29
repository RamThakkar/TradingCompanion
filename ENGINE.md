# Trading Engine

How the signal generation engine works, what it evaluates, and when it runs.

---

## How It Works

Every **5-minute candle close** during market hours (9:15 AM - 3:30 PM IST):

1. `AngelOneWebSocketService` receives live ticks via WebSocket
2. `MultiTimeframeCandleBuilder` builds 1m/5m/15m candles from ticks
3. On 5-min candle close → `TriggerSignalGenerationAsync` fires
4. `SpecSignalEngine.Evaluate()` runs all active setups
5. Signal (if any) is graded and broadcast via SignalR to dashboard

---

## Engine Pipeline (SpecSignalEngine)

```
5-min candle close
    │
    ├── Stage 0: Day Classification (once at 9:45 AM)
    │       → Trend / Range / VolatileEvent / LowVolatility
    │
    ├── Stage 5A: Compression Detection (every candle)
    │       → Compare 8-candle range vs session max range
    │       → If ratio ≤ 40% + touches ≥ 2 each side → Compressed
    │       → If duration holds + range ≤ 80pts → Armed
    │
    ├── Stage 7: Trade Limits
    │       → Max 3 signals/day/symbol
    │       → 15-min cooldown after last trade
    │       → Block before 9:20 AM or after 3:15 PM
    │
    ├── Setup 5: Compression Breakout (primary)
    │       → Fires when price breaks armed compression range
    │       → SL capped at 50pts
    │
    ├── Setup 3: Trend Pullback
    │       → EMA20 pullback on Trend Days
    │       → Requires trend alignment + volume
    │
    ├── Setup 4: Gap-and-Go
    │       → Gap ≥ 0.4× ATR, no fill in first 2 candles
    │       → SL capped at 80pts
    │
    └── Setup 6: Breakout Retest
            → After compression breakout, watches 90min for pullback
            → SL capped at 30pts
```

---

## Dead Zone (10:45 AM - 12:45 PM)

Engine blocks signals during lunch unless:
- Volume ≥ 1.5× average (volume override)
- Range ≥ 2× average (range expansion override)

---

## Day Classification Criteria

Runs once after 9:45 AM. Uses 10 conditions:

| Condition | Trend Score | Range Score | Volatile Score |
|-----------|-------------|-------------|----------------|
| Gap ≥ 0.4× ATR | +2 | | +1 |
| Flat open < 0.15× ATR | | +2 | |
| VIX > 18 | +1 | | +2 |
| VIX < 12 | | +2 | |
| VIX change > 3% | +1 | | +2 |
| First 15-min range > 1.3× avg | +2 | | |
| First 15-min range < 0.6× avg | | +2 | |
| 30-min directional ≥ 70% | +3 | | |
| 30-min mixed ≤ 50% | | +1 | |
| First 15-min volume > 1.3× avg | +2 | | |
| First 15-min volume < 0.6× avg | | +2 | |
| Expiry day | | | +3 (override) |

**Decision:**
- `volatileScore ≥ 4` OR expiry → VolatileEventDay
- `trendScore ≥ rangeScore + 2` → TrendDay
- `rangeScore ≥ trendScore + 2` → RangeDay (or LowVolatility if score ≥ 5)
- Ambiguous → RangeDay (safer default)

---

## Compression Detection

| Parameter | Value |
|-----------|-------|
| Compression window | Last 8 candles (40 min) |
| Session reference | Max range in any 12-candle sliding window |
| Compression ratio | Current range / session max ≤ 40% |
| Touch requirement | ≥ 2 touches on each boundary |
| Duration check | Last 6 candles within 120% of 8-candle range |
| Max range (Armed) | ≤ 80 pts |
| Armed timeout | 30 minutes (re-evaluates if no breakout) |

---

## Signal Rules

- Max 3 signals/day per symbol
- 15-minute cooldown after trade close
- All trades auto-closed at 3:15 PM IST
- Only Grade B+ or above broadcast
- HasFired dedup prevents duplicate signals

---

## Disabled Setups

| Setup | Reason | Win Rate |
|-------|--------|----------|
| ORB (Setup 1) | Poor live performance | 25% |
| VWAP Rejection (Setup 2) | Below threshold | 39% |
| Momentum Burst (Setup 8) | Contradicts radar, counter-trend noise | 26% |
