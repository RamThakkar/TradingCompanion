# Product Requirements Document (PRD)
## AI-Enabled Trading Journal — TradingCompanion

**Version:** 1.0  
**Author:** Ram Thakkar  
**Last Updated:** July 2026  
**Status:** Draft — Awaiting Review

---

## 1. Product Overview

### 1.1 What Is This?
A web-based trading journal application that digitizes the complete daily trading practice system — from pre-market preparation to post-market reflection, practice drills, and pattern recognition. Built specifically for Indian intraday option buyers (Nifty/BankNifty/Sensex).

### 1.2 Problem Statement
Indian intraday option buyers lose money primarily due to:
- Trading in chop/range conditions out of impatience (FOMO)
- Freezing when real trend moves start (because they just took losses)
- No structured process for pre-market bias formation
- No accountability system for rule compliance
- No way to spot their own behavioral patterns over time
- Paper journals are tedious and don't provide insights

### 1.3 Solution
A digital journal that:
1. **Auto-fills** data that's tedious to calculate (pivots, EMA, OHLC)
2. **Enforces** rules gently (alerts when you break your own rules)
3. **Detects** behavioral patterns you can't see in paper (edge hours, FOMO triggers)
4. **Gamifies** practice drills (Pause/Reversal accuracy tracking over time)
5. **Generates** weekly/monthly insights automatically

### 1.4 Target User
- **Primary:** Indian intraday option buyer (Nifty/BankNifty)
- **Style:** Uses 20 EMA, Pivot Points (S1/S2/R1/R2), Support/Resistance
- **Timeframes:** 5-min, 15-min, 1-hour, Daily, Weekly, Monthly
- **Broker:** Angel One (initially), expandable to Zerodha/others
- **Initial user:** Solo (the developer himself)

### 1.5 Platform
- **Phase 1:** Web application (React frontend + .NET Core 10 API + SQL Server)
- **Phase 2:** Mobile app (React Native — future)

---

## 2. User Personas

### 2.1 Primary Persona: "Ram" (Solo Intraday Trader)
- **Age:** 25-35
- **Capital:** ₹3-10 lakh
- **Style:** Option buyer, 2-4 trades/day, Nifty/BankNifty
- **Weakness:** Trades chop out of boredom, freezes on real moves
- **Tools used:** TradingView, Angel One, Telegram groups
- **Current process:** Paper journal (inconsistent), mental notes
- **Goal:** Consistent profitability through disciplined process
- **Tech comfort:** Can use web apps, prefers clean/fast UI

---

## 3. Feature List (Phased)

### Phase 1 — MVP (15-20 days) ✅
Core features that replace paper diary + add auto-calculations.

| # | Feature | Priority | Description |
|---|---|---|---|
| F1 | **Auth & Profile** | Must | Login, profile with capital/risk settings |
| F2 | **Daily Market Read** | Must | Form with all fields from paper diary (OHLC, structure, EMA, pivots, levels, bias) |
| F3 | **Auto-Fill Engine** | Must | Auto-fetch: OHLC, calculate Pivots, 20 EMA value from market data |
| F4 | **Trade Logger** | Must | Manual trade entry (Time, Setup, Entry, SL, Target, Exit, Pts, Rules?, Exited Because) |
| F5 | **Morning Validation** | Must | Quick form: Open price, 15-min action, Held/Invalidated/Unclear |
| F6 | **Reflection Section** | Must | 3 observations, 1 mistake, 1 good decision, emotion word |
| F7 | **Basic Dashboard** | Must | Today's P&L, win rate (7-day), rules compliance %, streak counter |
| F8 | **Weekly Review** | Should | Auto-populated bias scorecard, compliance %, drill scores |
| F9 | **Rule Engine (Basic)** | Should | Configurable rules (max trades, lunch zone, min R:R) — shows warnings |
| F10 | **Calendar View** | Should | Month overview — green (profit), red (loss), gray (no trade), marked expiry days |

### Phase 2 — AI + Integration (30 days after MVP)

| # | Feature | Priority | Description |
|---|---|---|---|
| F11 | **AI Pattern Detective** | Must | After 15+ trades: detects edge hours, FOMO patterns, worst time windows |
| F12 | **Broker Integration (Angel One)** | Must | Auto-import trades from broker — no manual entry needed |
| F13 | **Interactive Drill A** | Should | Chart replay with pause/reversal buttons, accuracy tracking |
| F14 | **AI Weekly Report** | Should | Auto-generated 1-page weekly summary with insights |
| F15 | **"Did I Wait?" Tracker** | Must | Visual graph of confirmation vs. jumping over time |
| F16 | **Flow vs Fake Detector** | Nice | Based on candle data, flag potential fake moves in real-time |

### Phase 3 — Scale + Mobile (60+ days)

| # | Feature | Priority | Description |
|---|---|---|---|
| F17 | **Multi-Broker Support** | Must | Zerodha Kite, Dhan, Fyers — user selects their broker |
| F18 | **Mobile App** | Must | React Native — core features (daily read, trade log, dashboard) |
| F19 | **AI Coach Messages** | Should | Contextual messages: "Market stretched", "Wait for retest" |
| F20 | **Community Features** | Nice | Share anonymized stats, compare with other traders |
| F21 | **Advanced Analytics** | Nice | Heatmaps, equity curve, Monte Carlo simulation |
| F22 | **Drill B Interactive** | Nice | AI generates narrative scenarios from past data |

---

## 4. User Stories (MVP — Phase 1)

### 4.1 Authentication
```
US-01: As a user, I can register with email/password so I can access my journal.
US-02: As a user, I can login and be redirected to my dashboard.
US-03: As a user, I can set my capital amount and risk % in profile settings.
```

### 4.2 Daily Market Read
```
US-04: As a trader, I can create a new daily read entry so I have a structured evening routine.
US-05: As a trader, OHLC data for Nifty and BankNifty is auto-filled when I create a new entry.
US-06: As a trader, Pivot Points (P, S1, S2, R1, R2) are auto-calculated from yesterday's OHLC.
US-07: As a trader, 20 EMA value is auto-filled from daily chart data.
US-08: As a trader, I can select Day Type (Trend/Range/Volatile), Close position (Top/Mid/Bot), Gap direction, etc. using quick-select buttons.
US-09: As a trader, I can write my bias sentence (Bullish/Bearish/No Bias + reason + invalidation level).
US-10: As a trader, the Agreement score (Monthly/Weekly/Daily/EMA) is auto-calculated from my selections.
US-11: As a trader, I can fill Morning Validation next day (Open, 15-min action, Held/Invalidated/Unclear, Did I Wait).
US-12: As a trader, I see a warning when EMA slope is "Flat" reminding me it's a chop zone.
```

### 4.3 Trade Logger
```
US-13: As a trader, I can log a trade with: Time, Setup, Entry, SL, Target, Exit, Points, Rules Followed (Y/N), Exited Because (R/F/FOMO/O).
US-14: As a trader, R:R is auto-calculated from Entry, SL, and Target.
US-15: As a trader, I see a warning if I try to log a 5th trade (max 4 rule).
US-16: As a trader, I see a warning if trade time is between 11:00-13:00 (lunch zone rule).
US-17: As a trader, I see a warning if R:R < 1.5 (minimum R:R rule).
US-18: As a trader, I can mark "Today I Will" (Trade Normal / Reduced Size / Observe Only) before market.
US-19: As a trader, the system shows my daily P&L running total as I add trades.
US-20: As a trader, I get an alert if daily loss exceeds ₹5,000 or 200 points.
```

### 4.4 Pre-Market Plan
```
US-21: As a trader, I can log my pre-market self-check (Calm? Chasing? Setups decided?).
US-22: As a trader, I can define Long Zone + SL + Target and Short Zone + SL + Target before market.
```

### 4.5 Reflection
```
US-23: As a trader, I can write 3 observations, 1 mistake, 1 good decision after market close.
US-24: As a trader, I can select an emotion word for the day.
US-25: As a trader, I can draw/upload a price sketch (optional).
```

### 4.6 Dashboard
```
US-26: As a trader, I see today's summary on login (P&L, trades, rules compliance).
US-27: As a trader, I see a 7-day rolling win rate and rules compliance %.
US-28: As a trader, I see my current streak (consecutive days of journaling).
US-29: As a trader, I see a monthly calendar with color-coded days (green/red/gray).
```

### 4.7 Weekly Review
```
US-30: As a trader, every Sunday I can see auto-populated weekly data (bias accuracy, compliance, P&L).
US-31: As a trader, I can add manual reflections (repeating mistake, improving at, next week's focus).
US-32: As a trader, I can see "Traded chop days" and "Froze on trend days" counts.
```

### 4.8 Rules Engine
```
US-33: As a trader, I can configure my rules (max trades, lunch zone, min R:R, loss limit) in settings.
US-34: As a trader, the system shows soft warnings (not blocks) when I'm about to break a rule.
US-35: As a trader, I can dismiss warnings and still log the trade (system tracks rule breaks).
```

---

## 5. Non-Functional Requirements

### 5.1 Performance
- Page load: < 2 seconds
- Auto-fill data fetch: < 3 seconds
- Trade save: < 1 second
- Dashboard render: < 2 seconds

### 5.2 Availability
- 99% uptime during market hours (9:00 AM - 3:45 PM IST)
- Can be down for maintenance outside market hours

### 5.3 Data
- All data stored in SQL Server
- Daily backup (automated)
- Data export to CSV/Excel (user can download)

### 5.4 Security
- JWT-based authentication
- HTTPS only
- Password hashing (bcrypt)
- Rate limiting on API
- No storing broker credentials (OAuth flow only, if broker supports)

### 5.5 Browser Support
- Chrome (primary — latest 2 versions)
- Edge (latest)
- Firefox (latest)
- Mobile browser responsive (not app, but usable)

### 5.6 Scalability (Future)
- Architecture should support multi-user (even though v1 is solo)
- Database schema should be tenant-ready
- API should be stateless (ready for load balancing)

---

## 6. Market Data Requirements

### 6.1 Data Needed Daily
| Data | Source | When Fetched | Frequency |
|---|---|---|---|
| Nifty OHLC (daily) | Angel One API / NSE | After 3:30 PM | Once/day |
| BankNifty OHLC (daily) | Angel One API / NSE | After 3:30 PM | Once/day |
| India VIX | NSE | After 3:30 PM | Once/day |
| 20-day EMA (Nifty) | Calculated from OHLC | After 3:30 PM | Once/day |
| Pivot Points | Calculated from yesterday's OHLC | Before 9:15 AM | Once/day |

### 6.2 Calculation Formulas
```
Pivot (P) = (High + Low + Close) / 3
R1 = (2 × P) - Low
S1 = (2 × P) - High
R2 = P + (High - Low)
S2 = P - (High - Low)

EMA(20) = (Close - EMA_prev) × (2/21) + EMA_prev
EMA Slope = Rising if today's EMA > yesterday's EMA
             Falling if today's EMA < yesterday's EMA
             Flat if difference < 0.1% of price
```

### 6.3 Data Source Options (prioritized)
1. **Angel One SmartAPI** (free with trading account, real-time + historical)
2. **NSE India website** (free, delayed, scraping needed)
3. **Yahoo Finance API** (free, 15-min delayed for Indian stocks)
4. **TwelveData / Alpha Vantage** (freemium, limited calls)

---

## 7. Trading Rules Configuration (Default Set)

These are the default rules pre-configured for the user. All editable in settings.

| Rule ID | Rule | Trigger | Action |
|---|---|---|---|
| R1 | Max trades per day | Trade count ≥ 4 | Warning: "Max trades reached" |
| R2 | Consecutive loss limit | 2 consecutive losses | Warning: "Take 30-min break" |
| R3 | Daily loss limit | P&L ≤ -₹5000 OR ≤ -200 pts | Warning: "Daily limit hit. Stop." |
| R4 | Lunch zone | Trade time 11:00-13:00 | Warning: "Lunch zone — sure?" |
| R5 | Minimum R:R | R:R < 1.5 | Warning: "R:R below minimum" |
| R6 | Flat EMA | EMA slope = Flat | Warning on Daily Read: "Chop zone" |
| R7 | Late trade | Trade time > 15:00 | Warning: "Too late for new trade" |

---

## 8. UI Screens (High Level)

### 8.1 Screen List
| Screen | Route | Description |
|---|---|---|
| Login | `/login` | Email + password |
| Register | `/register` | New account |
| Dashboard | `/` | Today's summary, calendar, streak |
| Daily Read | `/daily-read/:date` | The full daily market read form |
| Trade Log | `/trades/:date` | Trade table + pre-market + reflection |
| Weekly Review | `/weekly/:weekId` | Auto-populated + manual reflections |
| Monthly Summary | `/monthly/:month` | Stats grid, patterns, edge hours |
| Drill A | `/drill-a/:id` | Tabular pause/reversal log |
| Drill B | `/drill-b/:id` | Narrative free-form journal |
| Settings | `/settings` | Profile, rules config, capital, broker |
| History | `/history` | Paginated list of all daily reads |

### 8.2 Navigation
```
[Dashboard] ─── [Daily Read] ─── [Trade Log]
     │                                 │
     ├── [Weekly Review]               ├── [Pre-Market Plan]
     ├── [Monthly Summary]             └── [Reflection]
     ├── [Drills]
     │     ├── [Drill A]
     │     └── [Drill B]
     └── [Settings]
```

### 8.3 UI Principles (from your preference)
- SHORT and meaningful text (max 2 lines, under 30 words per message)
- Number first, explanation second
- Quick-select buttons (pills) over dropdowns
- Mobile-responsive but desktop-first
- Dark mode optional (default: light with purple/indigo accent)
- No clutter — every element must earn its screen space

---

## 9. Success Metrics

### 9.1 Process Metrics (what matters first)
| Metric | Target (Month 1) | Target (Month 3) |
|---|---|---|
| Journaling streak (consecutive days) | 15+ days | 20+ days |
| Rules compliance % | > 70% | > 85% |
| "Did I Wait?" ratio | > 60% Waited | > 80% Waited |
| Drill sessions per week | 2+ | 3+ |

### 9.2 Trading Metrics (outcome, tracked but not primary)
| Metric | Tracking Starts | Expected Improvement |
|---|---|---|
| Win rate | After 30 trades | +10-15% from baseline |
| Avg R:R | After 30 trades | > 1.5 consistently |
| Chop day trades | Weekly review | Decreasing trend |
| Edge hours identified | After 50 trades | Clear 2-hour window |

---

## 10. Constraints & Assumptions

### 10.1 Constraints
- Solo developer (1 person = limited scope per sprint)
- 15-20 days for MVP
- Indian market only (NSE — Nifty, BankNifty, Sensex)
- Market hours: 9:15 AM - 3:30 PM IST
- Angel One broker API (initially)
- Self-hosted or AWS (budget-conscious)

### 10.2 Assumptions
- User has TradingView or broker chart open separately (app doesn't show live charts in v1)
- User fills daily read in the evening (after 3:30 PM)
- User fills morning validation manually (9:15-9:30 AM)
- Trades are entered manually in v1 (auto-import in v2)
- Internet access available during market hours

### 10.3 Out of Scope (v1)
- Live chart display within the app
- Real-time price alerts
- Auto-trade execution
- Social/community features
- Mobile native app
- Multi-language support
- Backtesting engine

---

## 11. Risks & Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Angel One API rate limits / downtime | Can't auto-fill | Cache last data + manual entry fallback |
| Solo dev = slow velocity | Delayed delivery | Ruthless MVP scoping — cut nice-to-haves |
| Over-engineering AI features too early | Never launches | AI is Phase 2. Phase 1 = digital diary + auto-calc |
| User (you) doesn't journal consistently | App fails | Streak counter + minimal effort design (2-min quick log mode) |
| Market data inaccuracy | Wrong pivots/EMA | Cross-verify with TradingView for first 2 weeks |

---

## 12. Release Plan

### Phase 1 — MVP (Day 1-20)
**Goal:** Replace paper diary. Auto-fill what's tedious. Show basic stats.

| Week | Deliverable |
|---|---|
| Week 1 (Day 1-5) | Auth + Database + Daily Read form + Auto-fill engine |
| Week 2 (Day 6-10) | Trade Logger + Pre-market plan + Reflection |
| Week 3 (Day 11-15) | Dashboard + Calendar + Weekly Review |
| Week 4 (Day 16-20) | Rules engine (warnings) + Polish + Deploy |

### Phase 2 — AI + Broker (Day 21-50)
**Goal:** Add intelligence. Auto-import trades. Detect patterns.

### Phase 3 — Mobile + Scale (Day 51-90)
**Goal:** Mobile app. Multi-broker. Community.

---

## 13. Approval

| Role | Name | Status |
|---|---|---|
| Product Owner | Ram Thakkar | ☐ Pending Review |
| Developer | Ram Thakkar | ☐ Pending |
| Reviewer | — | ☐ — |

---

*Next document: **02-Database-Design.md** (will define all tables, relationships, and data model)*
