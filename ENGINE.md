# Trading Engine — The Brain

How the signal generation engine works, what criteria it evaluates, when it runs, and how it helps you trade.

---

## How It Works (30-Second Summary)

Every **15 minutes** during market hours, when a candle closes:

1. Engine loads last 50 candles + today's technical data
2. Runs **15 setups** in parallel — each checks its own conditions
3. Setups that trigger get scored by the **ProbabilityEngine** (0-100%)
4. Results are **ranked** — best score wins
5. Best signal is **broadcast** to your dashboard in real-time

You see: `BUY CALL 24,400 | SL: 24,380 | T1: 24,450 | Confidence: 82%`

---

## When Does It Run?

```
Market Opens (9:15 AM IST)
    │
    ├── 9:15 → First tick arrives via Angel One WebSocket
    ├── 9:30 → First 15-min candle closes → ENGINE RUNS
    ├── 9:45 → Second candle closes → ENGINE RUNS
    ├── 10:00 → ENGINE RUNS
    ├── ...every 15 minutes...
    ├── 15:15 → Last candle → ENGINE RUNS
    │
Market Closes (3:30 PM IST)
```

**Trigger:** Every 15-minute candle close (not time-based, DATA-based).

The engine ONLY runs when real price data confirms a candle has closed. No guessing, no stale data.

---

## The Pipeline (Step by Step)

```
┌─────────────────────────────────────────────────────────────────┐
│  STEP 1: DATA COLLECTION                                         │
│  ─────────────────────────────────────────────                   │
│  • Last 50 fifteen-minute candles (from SQL Server)              │
│  • Today's DailyData: EMA20, ATR14, ADX14, RSI14, VWAP          │
│  • Previous Day: High, Low, Open, Close (PDH/PDL/PDO/PDC)       │
│  • Market Context: Regime, VIX, IsExpiry, TradesToday            │
└───────────────────────────────┬─────────────────────────────────┘
                                │
                                ▼
┌─────────────────────────────────────────────────────────────────┐
│  STEP 2: SETUP EVALUATION (15 setups, priority-ordered)          │
│  ─────────────────────────────────────────────────────           │
│  Each setup checks:                                              │
│    ✓ Is it the right TIME? (9:30 setup won't fire at 2 PM)      │
│    ✓ Is it the right DAY? (Monday/Friday avoided by most)        │
│    ✓ Is the REGIME correct? (trend setup needs trending market)  │
│    ✓ Are PRICE CONDITIONS met? (breakout, pullback, rejection)   │
│    ✓ Is the CANDLE PATTERN valid? (strong body, pinbar, etc.)    │
│                                                                  │
│  If ALL conditions pass → Setup TRIGGERS with entry/SL/targets   │
└───────────────────────────────┬─────────────────────────────────┘
                                │
                                ▼
┌─────────────────────────────────────────────────────────────────┐
│  STEP 3: PROBABILITY SCORING (weighted average)                  │
│  ─────────────────────────────────────────────                   │
│                                                                  │
│  Final Score = (BaseWinRate × 30%)                               │
│              + (Last 6 Months WinRate × 25%)                     │
│              + (Last 12 Months WinRate × 25%)                    │
│              + (Current Month WinRate × 20%)                     │
│              + Regime Adjustment (+8 if match, -10 if mismatch)  │
│              + Time Adjustment (+5 if in window, -15 if outside) │
│                                                                  │
│  Example: VWAP Reclaim at 9:35 AM in HighVolatility regime       │
│    = (78 × 0.30) + (80 × 0.25) + (76 × 0.25) + (82 × 0.20)    │
│    + 8 (regime match) + 5 (time window)                          │
│    = 23.4 + 20 + 19 + 16.4 + 8 + 5 = 91.8%                     │
└───────────────────────────────┬─────────────────────────────────┘
                                │
                                ▼
┌─────────────────────────────────────────────────────────────────┐
│  STEP 4: RANKING & RECOMMENDATION                                │
│  ────────────────────────────────                                │
│  • All triggered setups ranked by ProbabilityScore (descending)  │
│  • #1 ranked signal marked as "Recommended" IF score ≥ 60%       │
│  • Signals with score < 45% marked "Avoid"                       │
│  • Results cached in Redis (15-min TTL)                          │
└───────────────────────────────┬─────────────────────────────────┘
                                │
                                ▼
┌─────────────────────────────────────────────────────────────────┐
│  STEP 5: BROADCAST                                               │
│  ────────────                                                    │
│  • Best signal sent to dashboard via SignalR (real-time)          │
│  • Market context updated (regime, VIX, ADX)                     │
│  • Signal stored in DB for performance tracking                  │
└─────────────────────────────────────────────────────────────────┘
```

---

## What Each Component Does

### SignalEngine (Orchestrator)

The conductor. It doesn't know HOW to trade — it coordinates:
- Loads data
- Calls each setup's `EvaluateAsync()`
- Passes results to ProbabilityEngine for scoring
- Ranks and broadcasts

### SetupBase (Template for all 15 setups)

Every setup inherits from this. It provides:

| Property | Purpose |
|----------|---------|
| `Type` | Which of the 27 setup types this is |
| `Priority` | Lower = evaluated first |
| `BaseWinRate` | Historical win % from backtesting |
| `BestRegimes` | Which market conditions this works in |
| `BestDays` | Which weekdays perform best |
| `AvoidDays` | Which days to skip |
| `TimeWindow` | When during the day this fires |

And helper methods:
- `IsRegimeMatch()` — does current market regime fit?
- `IsDayMatch()` — is today a good day for this setup?
- `IsTimeMatch()` — is current time within the window?
- `IsStrongCandle()` — is the candle body > 60% of range?
- `IsRejectionCandle()` — does it have a long wick (rejection)?
- `CreateSignal()` — build the signal with entry/SL/T1/T2
- `CalculateTargets()` — compute T1/T2 from risk:reward ratio

### ProbabilityEngine (Scorer)

Takes a triggered signal and asks: "How likely is this to work RIGHT NOW?"

Uses 4 data sources:
1. **Base win rate** (from 3 years of backtesting)
2. **Recent 6-month performance** (from live trade journal)
3. **Recent 12-month performance** (longer-term trend)
4. **Current month** (what's working THIS month)

Plus adjustments:
- **Regime bonus/penalty**: +8% if setup matches current regime, -10% if mismatch
- **Time bonus/penalty**: +5% if within optimal time window, -15% if outside
- **Sample size**: +2% if >100 historical signals (reliable), -5% if <20 (unreliable)

Output: A score from 0-100 with a recommendation:
- `≥ 75%` → "High Confidence" (take full position)
- `60-75%` → "Normal" (standard position)
- `45-60%` → "Low Confidence - Reduce Size"
- `< 45%` → "Avoid - Very Low Probability"

### CrashDetectionEngine (Safety Net)

Runs alongside signal generation. Checks 5 conditions simultaneously:

1. **Range Expansion** — current candle range > 2× average (volatility spike)
2. **ADX Spike** — ADX > 35 (extreme trend strength)
3. **VWAP Deviation** — price > 3% away from VWAP (overextended)
4. **Consecutive Red Candles** — 2+ strong bearish candles in a row
5. **Support Breakdown** — price breaks below Previous Day Low

If **3 or more** conditions are met → **CRASH ALERT** broadcast to dashboard.

Also detects pre-crash conditions:
- **Squeeze**: price hugging EMA with shrinking range → explosion coming
- **Institutional Dumping**: large red candles with tiny wicks → smart money selling

### RegimeCalculator (Market State)

Determines the current market "personality" using 4 factors:

| Factor | Trending Signal | Choppy Signal |
|--------|----------------|---------------|
| Monthly Range % | > 8% | < 5% |
| ADX Average | > 25 | < 20 |
| EMA Percentage | > 70% one-sided | 40-60% mixed |
| VIX Average | > 25 (high vol) | < 18 (low vol) |

Output regimes:
- `TrendingBullish` — strong uptrend, momentum setups work best
- `TrendingBearish` — strong downtrend, reversal setups dangerous
- `Choppy` — range-bound, mean-reversion setups work best
- `HighVolatility` — big moves, VWAP Reclaim and gap setups excel
- `Squeeze` — compression before explosion, wait for breakout
- `Crisis` — VIX > 35, reduce position size, only high-conviction trades

### ThreeTierConfirmationEngine (Anti-Fakeout)

Optional filter to eliminate false breakouts:

```
Tier 1: Breakout Detection (done by setup)
    ↓ signal is "pending"
Tier 2: Wait 2 candles — did price HOLD above breakout level?
    ↓ if yes → proceed; if price reversed back → CANCEL (fakeout!)
Tier 3: Final check — ADX > 25? RSI confirms direction? EMA alignment?
    ↓ if 3/5 conditions met → CONFIRMED signal
    ↓ if not → signal stays unconfirmed (lower confidence)
```

---

## The 15 Setups Explained

### Morning Scalps (9:15 - 9:45 AM)

| # | Setup | What It Looks For | Win Rate |
|---|-------|-------------------|----------|
| 1 | Opening Range Breakout | Price breaks above/below first 15-min candle high/low | 65% |
| 2 | Gap Fill Scalp | Gap down opens, first candle recovers >50% of gap | 70% |
| 3 | 9:30 Rejection Wick | Long wick rejection at key level in first 15 min | 68% |

### Morning Trend (9:30 - 11:30 AM)

| # | Setup | What It Looks For | Win Rate |
|---|-------|-------------------|----------|
| 4 | 10:00 AM Breakout | Post-opening range settles, then breaks out after 10 AM | 58% |
| 5 | 20 EMA Pullback | Trending market, price pulls back to touch 20 EMA then bounces | 70% |
| 6 | VWAP Reclaim | Gap down + price reclaims Previous Day Open with strong candle | **78%** |
| 7 | Trend Day Breakout | Sustained move in one direction, ride the momentum | 72% |

### Second Half (1:00 - 3:15 PM)

| # | Setup | What It Looks For | Win Rate |
|---|-------|-------------------|----------|
| 8 | Lunch Break Range | Tight range during lunch, trade the breakout after 1:15 PM | 62% |
| 9 | 2:00 PM Reversal | Price stretched 50+ pts from EMA, mean-reversion at 2 PM | 68% |
| 10 | Closing Momentum | Strong trend into close, ride last 30 minutes | 60% |

### Expiry Day (Thursdays)

| # | Setup | What It Looks For | Win Rate |
|---|-------|-------------------|----------|
| 11 | Expiry Breakout | Range compression on expiry day → breakout after 10 AM | 68% |
| 12 | Expiry Pin | Monthly expiry, bullish pinbar at weekly support level | 72% |

### Premium Alpha (Rare, High Win Rate)

| # | Setup | What It Looks For | Win Rate |
|---|-------|-------------------|----------|
| 13 | Oversold Gap Recovery | Oversold + gap down + first candle recovers >50% | **87%** |
| 14 | Weekly Pivot Trap | Price traps traders at weekly pivot, reverses sharply | **84%** |
| 15 | Monthly Expiry Pin | Pinbar at key level on monthly expiry | **81%** |

---

## Stop Loss & Targets

All setups use **fixed SL** with **dynamic targets** (calculated, with minimum floor):

| Category | Setups | Stop Loss | Min T1 | Min T2 | Actual Target |
|----------|--------|-----------|--------|--------|---------------|
| **Scalp/Morning** | 1, 2, 3, 6, 10 | **30 pts** | 30 pts | 60 pts | MAX(calculated, floor) |
| **Trend/Wider** | 4, 5, 7, 8, 9, 11, 12, 13, 14, 15 | **40 pts** | 60 pts | 70 pts | MAX(calculated, floor) |

**How target calculation works:**
```
risk = |entry - SL|                          (30 or 40 pts)
calculatedT1 = risk × 1.5                   (45 or 60 pts)
calculatedT2 = risk × 2.5                   (75 or 100 pts)

actualT1 = MAX(calculatedT1, minT1)          (whichever is BIGGER)
actualT2 = MAX(calculatedT2, minT2)          (whichever is BIGGER)
```

**Example — Scalp setup (SL=30):**
```
Entry: 24,400 | SL: 24,370 (30 pts risk)
calculatedT1 = 30 × 1.5 = 45 pts → MAX(45, 30) = 45 pts ✓
calculatedT2 = 30 × 2.5 = 75 pts → MAX(75, 60) = 75 pts ✓
T1: 24,445 | T2: 24,475
```

**Example — Trend setup (SL=40):**
```
Entry: 24,400 | SL: 24,360 (40 pts risk)
calculatedT1 = 40 × 1.5 = 60 pts → MAX(60, 60) = 60 pts ✓
calculatedT2 = 40 × 2.5 = 100 pts → MAX(100, 70) = 100 pts ✓
T1: 24,460 | T2: 24,500
```

**Why this approach:**
- SL is always predictable (30 or 40 pts — easy risk management)
- Targets scale UP on volatile days (bigger candles = bigger calculated targets)
- Targets never go BELOW the floor (guaranteed minimum R:R)
- Easy to change: just update minT1/minT2 values in each setup

> These values will be fine-tuned based on live trading performance.

---

### Before (Manual Trading)
- Watch 3 charts simultaneously
- Calculate EMA/ATR/RSI manually
- Remember 15 different setup rules
- Miss signals while calculating
- Emotional decisions during drawdowns
- No historical performance tracking

### After (With TradingCompanion)
- Engine watches all 3 symbols, all timeframes, all setups
- Signals delivered to your phone/screen in real-time
- Each signal comes with: exact entry, stop-loss, 2 targets, confidence score
- Historical win rate PROVEN with 3 years of data
- Crash detection warns you BEFORE the big drop
- Performance tracking shows which setups are working THIS month

### What You Do
1. Wait for signal notification
2. Check confidence score (take only ≥ 60%)
3. Execute the trade at the given entry price
4. Set stop-loss and targets as shown
5. Book 50% at Target 1, trail the rest
6. Log the result → system learns and improves scores

---

## Data Requirements

For the engine to generate accurate signals, it needs:

| Data | Source | Minimum Required |
|------|--------|-----------------|
| 15-min candles | Angel One API | Last 50 candles (~12.5 hours) |
| Daily candles | Angel One API | Last 50 days (for EMA/ATR/ADX/RSI) |
| DailyData record | Calculated daily | Today's indicators + PDH/PDL/PDO/PDC |
| Market Regime | Calculated weekly | Current regime (Trending/Choppy/etc.) |
| VIX | Angel One / cached | Today's India VIX value |
| Setup Accuracy | Trade Journal | Rolling 6/12 month win rates per setup |

---

## Performance Scoring Formula

```
┌──────────────────────────────────────────────────────────────┐
│                                                              │
│  FinalScore = (BaseRate × 0.30)     ← 3-year backtest       │
│             + (Rate6M × 0.25)       ← last 6 months live    │
│             + (Rate12M × 0.25)      ← last 12 months live   │
│             + (RateMonth × 0.20)    ← this month            │
│             + RegimeAdj             ← +8 or -10             │
│             + TimeAdj              ← +5 or -15              │
│             + SampleAdj            ← +2 or -5              │
│                                                              │
│  Capped at 0-100                                             │
│                                                              │
└──────────────────────────────────────────────────────────────┘
```

The system gets SMARTER over time — as you take trades and log results, the 6M/12M/Month rates update, and the probability scores become more accurate for YOUR trading style.

---

## Market Regime Detection

```
Monthly data (last 20 trading days) →

┌─────────────────────────┐
│ Range % > 8% → +1       │
│ Range % < 5% → -1       │
│ ADX > 25     → +1       │
│ ADX < 20     → -1       │
│ EMA% > 70%  → +1       │
│ EMA% < 30%  → +1 (bear)│
│ VIX > 25    → +2       │
│ VIX < 18    → -1       │
└────────┬────────────────┘
         │
         ▼
   Score ≥ 3 → TrendingBullish/Bearish
   Score ≥ 2 + VIX high → HighVolatility
   Score ≤ -2 → Choppy
   Range < 4% + EMA ~50% → Squeeze
   VIX > 35 → Crisis
```

---

## Why These Specific Setups?

All 15 setups were selected based on:

1. **3 years of backtesting** on Nifty 50, Bank Nifty, Sensex
2. **Minimum 60% win rate** over the testing period
3. **Risk:Reward ≥ 1.5:1** (risking 1 to make 1.5)
4. **Clear, mechanical rules** (no ambiguity in entry/exit)
5. **Different market conditions** covered (trending, choppy, high-vol, expiry)
6. **Non-overlapping time windows** (spread across the trading day)

The Premium Alpha setups (13-15) are rare (10-15 times per year) but have 80%+ win rates because they require very specific confluence of factors.

---

## Trading Rules (Built Into The System)

- Max **4 trades per day** (prevents overtrading)
- Stop after **2 consecutive losses** (protects capital)
- Book **50% at Target 1** (locks in profit)
- **Trail stop-loss** to entry after T1 hit (free trade)
- Exit if **no movement in 30 minutes** (time decay)
- Daily loss limit: **100 points** (hard stop)
- Expiry day: close all by **1:30 PM** (theta decay risk)
- **Wednesday = most aggressive** (historically best day)
- **Monday/Friday = cautious** (historically worst days)
