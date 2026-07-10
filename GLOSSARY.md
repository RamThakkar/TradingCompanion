# TradingCompanion — Complete Project Glossary

> A plain-English guide to every term, concept, and component used in this project.  
> Read this before showing the system to anyone — you'll be able to explain everything confidently.

---

## The Big Picture

**What does TradingCompanion do?**

It's a smart assistant that watches the Indian stock market (Nifty, BankNifty, Sensex) in real-time and:
- Detects trading opportunities using 22 pattern-detection algorithms
- Grades each signal (A+ to D) and only shows high-quality ones
- Tells you exactly: where to enter, where to put stop loss, and where to take profit
- Manages risk: position sizing, trailing stops, daily loss limits, 4-trade max

Think of it like having a senior analyst watching 3 screens simultaneously, doing math in milliseconds, and tapping you on the shoulder only when something is worth trading.

---

## Trading Terms

### Price & Movement

| Term | Plain English | Example |
|------|--------------|---------|
| **LTP (Last Traded Price)** | The most recent price. What you see on the screen right now. | "NIFTY LTP: 24,532.50" |
| **Bullish** | Market going UP. Buyers are winning. | Green candles, prices rising |
| **Bearish** | Market going DOWN. Sellers are winning. | Red candles, prices falling |
| **Trend** | The overall direction. Up = uptrend. Down = downtrend. Sideways = no trend. | "3-day uptrend" = market rising for 3 days |
| **Gap** | Market opens at a different price than yesterday's close. A "jump" overnight. | Closed at 24500, opened at 24600 = gap up 100 pts |
| **Range / Consolidation** | Market stuck in a box — not going up or down. Like a compressed spring. | "Market ranging between 24400-24500 for 2 hours" |
| **Squeeze** | Very tight range (low movement), followed by a sudden explosion in one direction. | "4 boring candles → BAM! 80-point spike" |
| **Breakout** | Price finally exits a range or breaks through a key level. Usually leads to a fast move. | "Nifty broke above 24500 resistance — breakout!" |
| **Reversal** | Market changes direction. Was going up, now going down (or vice versa). | "Bearish reversal at 25000" = was rising, now falling |
| **Volatility** | How much and how fast price is moving. High volatility = big swings. Low = calm. | Expiry days have high volatility |

### Candles & Patterns

| Term | Plain English | Example |
|------|--------------|---------|
| **Candle / Candlestick** | A bar that shows 4 prices in a time period: Open, High, Low, Close. The thick part is the "body" (difference between open and close). Thin lines are "wicks" (extremes). | A 15-min candle = what happened to price in those 15 minutes |
| **Body** | The thick colored part of a candle. Green = close > open (bullish). Red = close < open (bearish). | Big body = strong move. Small body = indecision |
| **Wick (Shadow)** | The thin lines above/below the candle body. Shows how far price went before coming back. | Long upper wick = "tried to go higher but got rejected" |
| **Body Ratio** | Body size divided by total candle range. Higher = stronger candle. | 70% body ratio = strong conviction candle |
| **Doji** | A candle where open ≈ close (tiny body). Shows indecision — market is confused. | Cross-shaped candle. Neither buyers nor sellers won. |
| **Pin Bar** | A candle with a very long wick on one side. Shows rejection of a price level. | Long lower wick = "market tried to go down but got bought up" |
| **Engulfing** | Current candle completely "swallows" the previous candle's body. Power shift signal. | Big green candle eating the previous small red candle = buyers took over |
| **Inside Bar** | Current candle fits entirely within the previous candle's range. Compression before explosion. | Small candle inside a big candle. Next move = breakout |
| **Strong Candle** | A candle with big body (>60% of range), small wicks. Clear directional conviction. | A candle that "means business" — not wishy-washy |

### Technical Indicators

| Term | Plain English | What It Tells You |
|------|--------------|-------------------|
| **ATR (Average True Range)** | Average movement per candle in points. Measures "how jumpy is this market?" | NIFTY ATR=35 means "Nifty typically moves 35 points per 15-min candle" |
| **ADX (Average Directional Index)** | Measures trend STRENGTH (not direction). Scale 0-100. | ADX > 25 = "there IS a trend". ADX < 20 = "market is going nowhere" |
| **EMA (Exponential Moving Average)** | A smoothed average of recent prices. Gives more weight to latest prices. Like asking "what's the recent trend?" | Price above EMA20 = uptrend. Price below = downtrend |
| **RSI (Relative Strength Index)** | "Is it too expensive or too cheap right now?" Scale 0-100. | RSI > 70 = overbought (might fall). RSI < 30 = oversold (might rise) |
| **VWAP (Volume Weighted Average Price)** | Average price weighted by volume. Where the "fair value" is for the day. Institutions use this as their benchmark. | Price above VWAP = bullish. Below = bearish |
| **VIX (Volatility Index)** | The "fear meter" of the market. Higher = more fear = bigger swings. | VIX < 15 = calm. VIX > 20 = nervous. VIX > 30 = panic |
| **Fibonacci Levels** | Math-based levels (23.6%, 38.2%, 50%, 61.8%) where price often bounces. Comes from a famous number sequence. | "Price pulled back to 61.8% Fibonacci and bounced = golden ratio working" |
| **Divergence** | Price goes one direction but an indicator (like RSI) goes opposite. Shows hidden weakness. | "Price made new high but RSI made lower high = bearish divergence = weakness hiding" |

### Support & Resistance

| Term | Plain English | Example |
|------|--------------|---------|
| **Support** | A price FLOOR. Market tends to bounce UP from here. More touches = stronger. | "Support at 24000 — tested 4 times" = market fell to 24000 and bounced 4 times |
| **Resistance** | A price CEILING. Market tends to bounce DOWN from here. | "Resistance at 25000 — rejected 3 times" |
| **S/R Level** | A level that acts as either support or resistance. | "Key S/R at 24500 — was resistance, now became support" |
| **Touch Count** | How many times a level was tested. More touches = more reliable. | "4-touch support" = very strong floor |
| **Pivot Point** | A calculated level from yesterday's high, low, close. Market makers watch these. | "Central pivot at 24,400" |
| **PDH / PDL / PDO / PDC** | Previous Day's High / Low / Open / Close. Yesterday's key levels. Market often reacts here. | "Price bounced off PDL" = fell to yesterday's low and reversed |
| **Liquidity Grab** | Price briefly pokes beyond a key level (triggering stop losses) then reverses sharply. A "fake breakout" designed to trap traders. | "Price went 10pts above PDH, grabbed stops, then crashed 100pts" |

### Trade Management

| Term | Plain English | Example |
|------|--------------|---------|
| **Entry Price** | The exact price where you enter the trade. | "Entry at 24,500" |
| **Stop Loss (SL)** | Your emergency exit. If trade goes wrong, you exit here to limit damage. | "SL at 24,465" = maximum loss is 35 points |
| **Target (T1/T2)** | Your profit goals. T1 = first target (take some profit). T2 = final target (close everything). | "T1: 24,560 (half exit), T2: 24,620 (full exit)" |
| **R:R (Risk-Reward Ratio)** | How much you can gain vs how much you risk. Higher = better. | SL=30pts loss, Target=60pts gain → R:R = 1:2 |
| **Position Sizing** | Calculating "how many lots should I trade?" based on risk tolerance. | Risk ₹5000 per trade, SL=35pts → Qty = 142 → 5 lots |
| **Lot Size** | Minimum quantity you must trade in F&O. Fixed per symbol. | NIFTY=25, BANKNIFTY=15, SENSEX=10 |
| **Trailing Stop** | A SL that MOVES in your favor as price goes up. Locks in profit while letting winners run. | "Entry 24500 → price hit 24550 → SL moved to 24500 (breakeven, can't lose now)" |
| **Breakeven** | Moving SL to entry price. Even if trade reverses now, you lose nothing. | "Trailing SL hit at breakeven = zero loss, zero gain" |
| **Cooldown** | Forced waiting period between trades. Prevents emotional revenge trading. | "30 minutes between trades after 10:30 AM" |
| **Scalp** | Very quick trade — in and out in minutes. Small profit, high probability. | "Scalped 20 points in 5 minutes" |
| **Max Drawdown** | The largest peak-to-trough loss during a period. How much you'd have been "underwater." | "Max drawdown: -₹8000" = worst point in the day was down ₹8000 |
| **Profit Factor** | Total profits divided by total losses. Above 1.5 is good. Above 2 is excellent. | "Profit factor 1.8" = for every ₹1 lost, you made ₹1.80 |
| **Win Rate** | Percentage of trades that are profitable. | "65% win rate" = 65 out of 100 trades make money |

### Market Structure

| Term | Plain English | Example |
|------|--------------|---------|
| **MTF (Multi-Timeframe)** | Looking at the same market on different zoom levels — Daily (big picture), Hourly (medium), 15-min (entry), 5-min (scalp). | "All timeframes bullish = very high conviction BUY" |
| **Alignment** | When multiple timeframes agree on direction. The more aligned = the stronger the signal. | "Daily + Hourly + 15-min all bullish = FULLY ALIGNED" |
| **Daily Bias** | What's the big-picture direction today? Checked first, before any trade decision. | "Daily bias: bullish (price above daily EMA20)" |
| **Market Regime** | The current "mode" of the market. Trending? Choppy? Volatile? Squeezing? | "Regime: TrendingBullish" → use trend-following setups |
| **Higher High (HH)** | Each peak is higher than the last. Confirms uptrend. | Peak 1 at 24300, Peak 2 at 24500, Peak 3 at 24700 = HH |
| **Lower Low (LL)** | Each dip is lower than the last. Confirms downtrend. | Dip 1 at 24500, Dip 2 at 24300 = LL |
| **OI (Open Interest)** | Total outstanding F&O contracts. Shows commitment of money in the market. | Rising OI + rising price = strong bullish conviction |

### Indian Market Specifics

| Term | Plain English | Example |
|------|--------------|---------|
| **Nifty 50** | India's top 50 stocks index. The main benchmark. | "Nifty at 24,500" |
| **BankNifty** | Index of top banking stocks. More volatile than Nifty. | Moves 2-3× faster than Nifty |
| **Sensex** | BSE's 30-stock index. Oldest Indian index. | Similar to Nifty but different exchange (BSE vs NSE) |
| **F&O (Futures & Options)** | Derivative contracts. You trade "contracts" not actual stocks. Leverage = amplified gains/losses. | "Buying NIFTY 24500 Call option" |
| **Expiry Day** | Day when F&O contracts expire. Weekly = every Thursday. Monthly = last Thursday. | "Thursday = expiry. High volatility, big moves." |
| **FII / DII** | Foreign / Domestic Institutional Investors. Big money players. | "FII bought ₹2000cr, DII sold ₹500cr" |
| **Quarterly Rebalancing** | Every quarter (Jan/Apr/Jul/Oct), institutions rebuild portfolios. Creates big directional moves in first week. | "First week of April = mutual funds rebalancing = 200pt moves" |
| **Angel One SmartAPI** | Our broker's API connection. Through this we get live data and can place orders. | Live prices, candle data, order placement |
| **NSE / BSE** | National Stock Exchange / Bombay Stock Exchange. Two Indian exchanges. | NIFTY & BANKNIFTY on NSE. SENSEX on BSE. |

---

## Signal Quality Grades

| Grade | Score | Meaning | What To Do |
|-------|-------|---------|------------|
| **A+** | 80-100% | Everything aligned. MTF, S/R, Fibonacci, strong candle, trend. Perfect storm. | Full position. Don't hesitate. |
| **A** | 70-80% | Very strong. Most factors align, one minor concern. | Normal position. Take the trade. |
| **B** | 60-70% | Good enough. Meets minimum criteria. | Reduced position. Proceed with caution. |
| **C** | 50-60% | Weak. Low confidence. | SKIP unless R:R > 2.5:1 |
| **D** | <50% | Garbage. Filtered out. | Never traded. Never shown on dashboard. |

**Only Grade B and above get broadcast to the dashboard.**

---

## Our 22 Active Setups (Plain English)

| # | Name | One-Line Explanation |
|---|------|---------------------|
| 1 | Opening Range Breakout | First 15 minutes form a range. When price breaks out = strong move. |
| 2 | Gap Fill Scalp | Market opened with a gap. Often comes back to fill it. Quick profit. |
| 3 | 9:30 Rejection Wick | At 9:30, a long wick candle = market rejected that price. Trade opposite direction. |
| 4 | 10 AM Breakout | After morning chaos settles by 10 AM, the REAL direction reveals itself. |
| 5 | 20 EMA Pullback | Market trending. Pulls back to its average (EMA20), then bounces and continues. Buy the dip. |
| 6 | VWAP Reclaim | Price was below institutional average (VWAP). Breaks back above = bullish shift. |
| 7 | Trend Day Breakout | Everything aligned — EMA, RSI, ADX. It's clearly a trending day. Ride the wave. |
| 8 | Lunch Break Range | Market goes quiet during lunch. When it breaks out of that quiet box = trade the breakout. |
| 9 | 2 PM Reversal | **DISABLED** (0% win rate in backtesting — doesn't work) |
| 10 | Closing Momentum | Last hour has strong moves as institutions close positions before EOD. |
| 11 | Expiry Breakout | Thursday (expiry) morning breakout with high volume and clear direction. |
| 12 | Expiry Pin | On expiry, market gets "pinned" to a level. When it unpins = explosive move. |
| 13 | Oversold Gap Recovery | Market gapped down hard AND RSI < 30 (oversold). Recovery bounce is likely. |
| 14 | Weekly Pivot Trap | Price faked a break of weekly pivot level, trapped traders, then reversed. |
| 15 | Monthly Expiry Pin | Monthly expiry is crazier than weekly. Pin + unpin = large directional move. |
| 16 | ADX Breakout | Market was sleeping (low ADX). ADX just crossed 25 = NEW TREND starting. Get in early. |
| 17 | ATR Spike Scalp | Market was in tight range for 4+ candles. ONE explosive candle = catch the spike. Quick scalp. |
| 18 | RSI Divergence | Price made new high but RSI didn't follow = hidden weakness. Reversal coming. |
| 20 | PDH Liquidity Grab | Price poked above yesterday's high (grabbed stop losses), then reversed down. Trap! |
| 21 | PDL Liquidity Grab | Price poked below yesterday's low (grabbed stop losses), then reversed up. Trap! |
| 23 | Inside Bar Explosion | One candle completely fits inside previous candle (compression). Next candle = explosion. |
| 24 | Engulfing Breakout | Current candle completely swallows previous candle. New party in control. Trade their direction. |
| 27 | Quarterly Rebalancing | First week of quarter = institutions rebuilding positions = big directional moves. Ride with them. |

---

## Key Numbers

| Rule | Value | Why |
|------|-------|-----|
| Max trades per day | 4 | Overtrading = losses. Quality > quantity. |
| Risk per trade | 1% of capital | ₹5L capital → max ₹5000 risk per trade |
| After 2 losses in a row | Risk drops to 0.5% | Protect capital during bad streak |
| Daily loss limit | -₹5000 or -200 pts | Stop trading. Come back tomorrow fresh. |
| Cooldown between trades | 30 minutes (after 10:30 AM) | Prevent emotional revenge trading |
| Minimum grade to broadcast | B (60%+ confidence) | Don't pollute screen with weak signals |
| Trailing stop: breakeven trigger | +0.5× ATR profit | "I won't let this winning trade become a loss" |
| Trailing stop: start trailing | +0.8× ATR profit | "Now I'll lock in more profit as price moves" |
| Max hold time | 6 candles (1.5 hours) | Don't let a trade hang forever |
| Stop after consecutive losses | 2 losses in a row | Take a break. Reset mentally. |

---

## Architecture (How The System Is Built)

```
┌─────────────────────────────────────────────────────────┐
│                    DASHBOARD (index.html)                │
│  Live prices, signals, P&L, S/R levels, MTF alignment   │
└───────────────────────────┬─────────────────────────────┘
                            │ SignalR (real-time push)
┌───────────────────────────▼─────────────────────────────┐
│                    API LAYER (.NET 10)                   │
│  Controllers, SignalHub, Middleware, Error Handling      │
└───────────────────────────┬─────────────────────────────┘
                            │
┌───────────────────────────▼─────────────────────────────┐
│                    CORE ENGINE                           │
│  SignalEngine → 22 Setups → Quality Grader → Broadcast  │
│  TrailingStopManager, PositionSizing, DailyPnLTracker   │
│  SupportResistanceEngine, MultiTimeframeAnalyzer        │
│  ProbabilityEngine, CrashDetection                      │
└───────────────────────────┬─────────────────────────────┘
                            │
┌───────────────────────────▼─────────────────────────────┐
│                    INFRASTRUCTURE                        │
│  Angel One SmartAPI (market data)                       │
│  PostgreSQL/SQL Server (historical candles, trades)     │
│  Redis (caching signals, market context)                │
│  Hangfire (background jobs: data fetch, backfill)       │
└─────────────────────────────────────────────────────────┘
```

---

## How to Explain the System (30-Second Pitch)

> "TradingCompanion is a real-time trading signal platform for Indian index derivatives. It uses 22 pattern-detection algorithms across multiple timeframes, grades each signal from A+ to D, and only shows high-probability trades. Built-in risk management includes position sizing, trailing stops, and daily P&L limits. Backtesting shows approximately 60-65% win rate with positive profit factor."

---

## How It Makes Decisions (If Someone Asks)

> "Three layers of confirmation:
> 1. **Daily timeframe** — what's the big picture? Bullish or bearish?
> 2. **Hourly structure** — does the medium-term trend agree?
> 3. **Entry timeframe** (5/15 min) — find the exact entry point
> 
> Only when all 3 agree AND the signal passes quality grading (S/R confluence, Fibonacci, candle strength) does it generate a trade signal. Then the system also calculates exact position size based on your capital and risk tolerance."

---

## Frequently Asked Questions

**Q: What's the win rate?**  
A: Backtesting shows 60-65% overall. Some individual setups (like RSI Divergence, Quarterly Rebalancing) hit 68-70%.

**Q: How many trades per day?**  
A: Maximum 4. Most days it generates 2-3. Quality over quantity.

**Q: What markets does it trade?**  
A: Indian index derivatives only — NIFTY 50, BANK NIFTY, SENSEX. No individual stocks.

**Q: Is it fully automated?**  
A: Currently it generates signals. You decide whether to execute. Phase 2 will add auto-execution via broker API.

**Q: What makes it different from other trading bots?**  
A: Multi-layer confirmation (not just one indicator), quality grading (filters out 40% of signals), dynamic position sizing, trailing stops, and institutional-level risk management.

**Q: What technology is it built on?**  
A: .NET 10 (C#), SignalR for real-time updates, Redis for caching, Angel One SmartAPI for market data, Clean Architecture design.

---

*Last updated: July 2026*
