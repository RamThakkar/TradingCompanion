namespace TradingCompanion.Domain.Enums;

public enum SignalType
{
    BuyCall = 0,
    BuyPut = 1,
    NoTrade = 2
}

public enum SetupType
{
    // ===== Morning Scalps =====
    Setup1_OpeningRangeBreakout = 1,
    Setup2_GapFillScalp = 2,
    Setup3_930RejectionWick = 3,

    // ===== Morning Trend =====
    Setup4_10AMBreakout = 4,
    Setup5_20EMAPullback = 5,
    Setup6_VWAPReclaim = 6,
    Setup7_TrendDayBreakout = 7,

    // ===== Second Half =====
    Setup8_LunchBreakRange = 8,
    Setup9_2PMReversal = 9,
    Setup10_ClosingMomentum = 10,

    // ===== Expiry Day =====
    Setup11_ExpiryBreakout = 11,
    Setup12_ExpiryPin = 12,

    // ===== Premium Alpha =====
    Setup13_OversoldGapRecovery = 13,
    Setup14_WeeklyPivotTrap = 14,
    Setup15_MonthlyExpiryPin = 15,

    // ===== Additional Setups =====
    Setup16_ADXBreakout = 16,
    Setup17_ATRSpike = 17,
    Setup18_RSIDivergence = 18,
    Setup19_EventDayReversal = 19,
    Setup20_PDHLiquidityGrab = 20,
    Setup21_PDLLiquidityGrab = 21,
    Setup22_PDOBounce = 22,
    Setup23_InsideBarExplosion = 23,
    Setup24_EngulfingBreakout = 24,
    Setup25_BTST = 25,
    Setup26_MonthlyOpenReversal = 26,
    Setup27_QuarterlyExpiryBeast = 27
}

public enum MarketRegime
{
    TrendingBullish,
    TrendingBearish,
    Choppy,
    HighVolatility,
    Squeeze,
    Crisis
}

public enum TradeStatus
{
    Open,
    Closed,
    SLHit,
    T1Hit,
    T2Hit,
    ManuallyClosed
}

public enum TimeFrame
{
    OneMinute = 1,
    FiveMinute = 5,
    FifteenMinute = 15,
    Daily = 1440
}

public enum CandleStrength
{
    StrongBullish,
    StrongBearish,
    BullishPinbar,
    BearishPinbar,
    Doji,
    Neutral
}

public enum SymbolType
{
    Nifty50,
    BankNifty,
    Sensex
}


public enum TradeDirection
{
    Long = 0,
    Short = 1
}
