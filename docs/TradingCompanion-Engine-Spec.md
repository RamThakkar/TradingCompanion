# TradingCompanion Engine Specification

Technical spec for the SpecSignalEngine — the core signal generation system.

---

## Overview

The engine runs on every **5-minute candle close** during market hours. It evaluates 4 active setups and broadcasts signals via SignalR.

**Entry point:** `SpecSignalEngine.Evaluate(symbol, candles, historicalCandles, dailyData, vix, prevVix, isExpiry)`

**Output:** `SpecSignal` or `null` (no signal)

---

## Stage 0: Day Classification

Runs once per day at 9:45 AM (after 6 five-min candles).

**Input:** First 30 min of 5-min candles + dailyData + VIX

**Conditions scored:**
1. Gap vs ATR (trend: +2 if gap ≥ 0.4× ATR)
2. VIX level (volatile: +2 if > 18)
3. VIX change (volatile: +2 if > 3%)
4. First 15-min range vs 20-day avg
5. First 30-min directional bias
6. First 15-min volume vs 20-day avg
7. Expiry day flag (volatile: +3, auto-override)

**Output:** DayType enum + Confidence %

---

## Stage 5A: Compression Detection

Runs on every 5-min candle close. Core of the system.

**Algorithm:**
1. Calculate session max range (widest 12-candle window before current)
2. Measure current 8-candle range
3. Compression ratio = current range / session max
4. Check touch count (bounces off boundaries)
5. Verify duration (last 6 candles contained)
6. Check range width ≤ 80pts (SL cap)

**Thresholds:**
- Path A: ratio ≤ 0.40 + touches ≥ 2/2
- Path B: ratio ≤ 0.50 + touches ≥ 3/3
- Path C: range ≤ 50pts + ratio ≤ 0.60 + touches ≥ 2/2

**Armed = IsCompressed + Duration + Range ≤ 80pts**

**Timeout:** If armed > 30 min without breakout → re-detect fresh

---

## Setup 5: Compression Breakout

**Trigger:** Price breaks above RangeHigh or below RangeLow of armed compression

**Entry:** Breakout candle close
**SL:** Opposite side of range (capped at 50pts)
**Target:** Range width × 1.5 (minimum R:R 1.5)

**Filters:**
- Not in cooldown
- HasFired dedup check
- Day allows compression setups

---

## Setup 3: Trend Pullback

**Trigger:** Price pulls back to EMA20 on a Trend Day, then resumes

**Conditions:**
- Day classified as TrendDay
- Price touched EMA20 zone (within 0.3× ATR)
- Bounce candle closes in trend direction
- ADX > 20

**SL:** Below pullback low (or above for shorts)
**Target:** Previous swing high/low

---

## Setup 4: Gap-and-Go

**Trigger:** Large gap (≥ 0.4× ATR) that doesn't fill in first 2 candles

**Conditions:**
- Gap ≥ 0.4× ATR from PDC
- First 2 candles don't close gap
- Direction aligns with gap
- Day classified as TrendDay or VolatileEventDay

**SL:** PDC (capped at 80pts)
**Target:** Gap size × 1.5 from entry

---

## Setup 6: Breakout Retest

**Trigger:** After compression breakout fires, price pulls back to broken level

**Conditions:**
- Registered breakout from Setup 5 within last 90 minutes
- Price retests broken level (within 5pts)
- Holds for 1+ candle (doesn't break back through)

**SL:** Capped at 30pts
**Target:** Original Setup 5 target

---

## Signal Grading

| Grade | Confidence | Broadcast? |
|-------|-----------|-----------|
| A+ | ≥ 80 | Yes |
| A | ≥ 70 | Yes |
| B | ≥ 60 | Yes |
| C | < 60 | No |
| D | < 50 | No |

**Confidence factors:** Volume confirmed, with-trend, day type match, R:R ratio

---

## Trade Management

Handled by `TradeMonitorJob` (Hangfire, runs every 15 seconds):

- T1 partial close (50% at Target 1)
- Trailing stop (move SL to breakeven after T1)
- Auto-close at 3:15 PM IST
- 45-min timeout (close if no profit)
- P&L broadcast after each close
