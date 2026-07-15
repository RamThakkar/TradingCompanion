# TradingCompanion — Intraday Option Buying Engine (NIFTY / BANKNIFTY / SENSEX)

Built as a mentor+engineer would build it for himself: mechanical, backtestable, no live discretion at the trigger point.

**Data note:** every "volume" condition refers to the **underlying futures contract's volume** (not option volume) — see Stage 10.

---

## STAGE 0 — Day Classification (run BEFORE any setup fires)

### 10 Conditions to classify the day type

1. Pre-market gap size vs 20-day ATR
2. India VIX level vs its own 10-day average
3. India VIX % change from previous close
4. GIFT Nifty / SGX overnight move vs prior day's range
5. First 15-min range as % of 20-day average
6. First 30-min directional bias (≥70% same direction = trend)
7. Volume in first 15 min vs 20-day average
8. IV Percentile/Rank of ATM options
9. Global cues alignment
10. Day-of-week/event flag

**Output:** Trend Day / Range Day / Volatile-Event Day / Low-Volatility Day

---

## SETUP 1 — Opening Range Breakout (ORB)
*Best for: Trend Day or Volatile-Event Day only*

1. Day classified as Trend or Volatile-Event (Stage 0 gate)
2. Opening range = High/Low of first 15-min candle
3. Range width ≥ 0.3×ATR
4. Trigger candle (1-min) closes beyond range
5. Trigger candle volume ≥ 1.5× average of prior 10 candles
6. Confirmation: next candle does not close back inside
7. Confirmation gives back ≤ 30% of trigger candle's range
8. Direction agrees with higher-timeframe trend bias
9. No conflicting S/R within 0.5×ATR of entry
10. Time filter: 9:20–10:30 AM or after 12:45 PM

**SL:** Midpoint of OR | **T1:** 1× range, book 50% | **T2:** Trail

---


## SETUP 2 — VWAP Rejection (DISABLED — re-enable after 100+ trades on Setup 1+5)

## SETUP 3 — Trend Day Pullback (DISABLED — optional third after Setup 1+5 prove edge)

## SETUP 4 — Gap and Go (DISABLED — re-enable after 100+ trades on Setup 1+5)

---

## STAGE 5A — Range/Compression Detection Logic

```
range_high = MAX(high, last 12 candles)
range_low  = MIN(low, last 12 candles)
range_width = range_high - range_low

current_atr = ATR(14) as of now
prior_atr   = ATR(14) as of 24 candles ago

touches_high = count(candles where high >= range_high - 0.1*ATR AND close < range_high)
touches_low  = count(candles where low  <= range_low  + 0.1*ATR AND close > range_low)

compression_flag = (
    range_width <= 0.4 * current_atr
    AND current_atr <= 0.65 * prior_atr
    AND touches_high >= 2
    AND touches_low  >= 2
)
```

---

## SETUP 5 — Range Compression Breakout ("Coiled Spring")
*Primary money-making setup*

1. compression_flag = TRUE from Stage 5A
2. Compression persisted ≥ 45–60 minutes
3. (folded into Stage 5A touch-count)
4. Volume during compression declining
5. Bollinger Band width at relative low (optional)
6. Breakout candle volume ≥ 1.8× compression average
7. Breakout candle body ≥ 60%
8. Confirmation: next candle continues, gives back ≤ 30%
9. Direction agrees with day's bias OR fresh signal on Range Day
10. IV expansion check (optional)

**SL:** Opposite side of range | **T1:** 1× range, book 40-50% | **T2:** Trail

---

## STAGE 9 — Time Windows

| Window | Action |
|--------|--------|
| 9:15–9:20 | Observe only |
| 9:20–10:30 | Primary trading window |
| 10:45–12:45 | Dead zone (no trades unless volume 1.5×+ override) |
| 12:45–1:30 | Setup 5 primary window |
| 2:45–3:30 | Manage only, no new entries |

---

## STAGE 10 — Indicators

| Indicator | Role |
|-----------|------|
| ATR | Core — SL/target/compression |
| VIX | Stage 0 context |
| 20 EMA | Directional filter only (never crossover trigger) |
| Candle body/wick | Confirmation logic |
| **Futures Volume** | Breakout confirmation (NOT option volume) |
| ADX | Stage 0 ONLY (never live trigger) |

---

## STAGE 12 — Option Execution Rules

1. Strike: ATM or 1-strike ITM preferred
2. Liquidity check before entry (bid-ask spread)
3. Limit orders preferred
4. No overnight holding — square off by 3:15 PM
5. Expiry-day gamma awareness
6. Include real costs in expectancy math

---

## STAGE 13 — Anti-Revenge / Cooldown

- 15-min cooldown after any stopped-out trade
- 2 consecutive losses in same setup → disable for rest of session

---

## STAGE 7 — Money Management

- Risk per trade: 1-2% of capital
- Daily loss limit: 3× avg risk
- Max trades/day: 3
- 2 consecutive losses → stop for session
