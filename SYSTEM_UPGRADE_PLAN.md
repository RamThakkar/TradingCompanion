# System Upgrade Plan

Current state and next steps for TradingCompanion.

---

## Current State (July 2026)

### Working Well
- Day Type classification (Trend/Range/Volatile/LowVol)
- Compression detection + armed state
- Movement Radar (0-85 score with direction)
- Live price + change from Angel One WebSocket
- Dashboard state persistence across page refresh
- Per-symbol radar on tab switch

### Needs Improvement
- **Signal win rate**: 15% live vs 50% backtest — signals paused
- **Volume data**: Futures volume=0 in some conditions (SnapQuote mode fix deployed)
- **PDC accuracy**: Fixed with REST re-auth, but REST API occasionally fails

---

## Phase 1: Fix Fundamentals (Current)

| Task | Status |
|------|--------|
| Fix PDC from Angel One API (re-auth) | Done (PR #116) |
| Fix volume=0 (SnapQuote mode for futures) | Deployed (PR #119/#121) |
| Disable Momentum Burst (26% WR) | Done (PR #117) |
| Compression 30-min re-evaluate | Done (PR #115) |
| Dashboard state on page refresh | Done (PR #112-115) |

---

## Phase 2: Validate Signals (Next)

Before re-enabling live signals:

1. **Confirm volume flows** — check `docker logs tc-api | grep "Futures tick"` during market hours
2. **Paper trade 2 weeks** — signals fire but don't act, track results
3. **Compare live vs backtest** — if WR < 40% after fixes, signals need redesign
4. **Tighten filters** — only fire with ADX > 25, only with-trend, wider SL

---

## Phase 3: Signal Redesign (If Needed)

If paper trade still shows poor WR after volume/PDC fixes:

- **Remove time-based entries** — only fire on actual price action (break of level)
- **Add confirmation candle** — don't enter on breakout candle, wait for close above
- **Widen SL** — current SL too tight for live slippage
- **Reduce to 2 setups** — only Compression + Gap-and-Go (highest backtest WR)
- **Add market context filter** — don't fire if VIX rising + ADX < 20

---

## Phase 4: Future Enhancements

- Weekly P&L summary email
- Trade journal integration (auto-fill entry/exit from signals)
- Multi-symbol compression correlation (if NIFTY + BANKNIFTY both compress = stronger)
- Option chain data integration (OI, IV for strike selection)
- Mobile push notifications for armed compression
