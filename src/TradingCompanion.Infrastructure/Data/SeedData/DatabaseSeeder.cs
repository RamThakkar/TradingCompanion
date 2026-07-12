using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.SeedData;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(ApplicationDbContext context)
    {
        // ===== 1. SEED SYMBOLS =====
        if (!context.Symbols.Any())
        {
            var symbols = new List<Symbol>
            {
                new Symbol
                {
                    Name = "Nifty 50",
                    Code = "NIFTY",
                    Type = SymbolType.Nifty50,
                    AngelOneToken = "99926000",
                    Exchange = "NSE",
                    LotSize = 65,
                    TickSize = 0.05m,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                },
                new Symbol
                {
                    Name = "Bank Nifty",
                    Code = "BANKNIFTY",
                    Type = SymbolType.BankNifty,
                    AngelOneToken = "99926009",
                    Exchange = "NSE",
                    LotSize = 35,
                    TickSize = 0.05m,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                },
                new Symbol
                {
                    Name = "Sensex",
                    Code = "SENSEX",
                    Type = SymbolType.Sensex,
                    AngelOneToken = "99919000",
                    Exchange = "BSE",
                    LotSize = 20,
                    TickSize = 0.05m,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                }
            };

            await context.Symbols.AddRangeAsync(symbols);
            await context.SaveChangesAsync();
        }

        // ===== 2. SEED SETUP ACCURACY (Initial Values) =====
        if (!context.SetupAccuracies.Any())
        {
            var setupAccuracies = new List<SetupAccuracy>();

            // All 27 setups with initial win rates
            var setupNames = Enum.GetNames(typeof(SetupType));
            foreach (var setupName in setupNames)
            {
                if (Enum.TryParse<SetupType>(setupName, out var setupType))
                {
                    var winRate = GetBaseWinRate(setupType);

                    setupAccuracies.Add(new SetupAccuracy
                    {
                        SetupType = setupName,
                        WindowMonths = 6,
                        TotalSignals = 0,
                        SuccessfulTrades = 0,
                        WinRate = winRate,
                        AvgRiskReward = 1.5m,
                        CalculatedAt = DateTime.UtcNow
                    });

                    setupAccuracies.Add(new SetupAccuracy
                    {
                        SetupType = setupName,
                        WindowMonths = 12,
                        TotalSignals = 0,
                        SuccessfulTrades = 0,
                        WinRate = winRate,
                        AvgRiskReward = 1.5m,
                        CalculatedAt = DateTime.UtcNow
                    });
                }
            }

            await context.SetupAccuracies.AddRangeAsync(setupAccuracies);
            await context.SaveChangesAsync();
        }

        // ===== 3. SEED DEFAULT REGIME =====
        if (!context.RegimeLogs.Any())
        {
            var symbol = context.Symbols.FirstOrDefault(s => s.Code == "NIFTY");
            if (symbol != null)
            {
                var regime = new RegimeLog
                {
                    SymbolId = symbol.Id,
                    RegimeDate = DateTime.UtcNow.Date,
                    Regime = MarketRegime.Choppy,
                    Score = 0,
                    MonthlyRangePercent = 5.5m,
                    ADXValue = 25,
                    EMAPercentage = 60,
                    VIXAverage = 20,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                await context.RegimeLogs.AddAsync(regime);
                await context.SaveChangesAsync();
            }
        }
    }

    private static decimal GetBaseWinRate(SetupType setup)
    {
        return setup switch
        {
            SetupType.Setup1_OpeningRangeBreakout => 65m,
            SetupType.Setup2_GapFillScalp => 70m,
            SetupType.Setup3_930RejectionWick => 68m,
            SetupType.Setup4_10AMBreakout => 58m,
            SetupType.Setup5_20EMAPullback => 70m,
            SetupType.Setup6_VWAPReclaim => 78m,
            SetupType.Setup7_TrendDayBreakout => 72m,
            SetupType.Setup8_LunchBreakRange => 62m,
            SetupType.Setup9_2PMReversal => 68m,
            SetupType.Setup10_ClosingMomentum => 60m,
            SetupType.Setup11_ExpiryBreakout => 68m,
            SetupType.Setup12_ExpiryPin => 72m,
            SetupType.Setup13_OversoldGapRecovery => 87m,
            SetupType.Setup14_WeeklyPivotTrap => 84m,
            SetupType.Setup15_MonthlyExpiryPin => 81m,
            SetupType.Setup16_ADXBreakout => 65m,
            SetupType.Setup17_ATRSpike => 62m,
            SetupType.Setup18_RSIDivergence => 68m,
            SetupType.Setup19_EventDayReversal => 65m,
            SetupType.Setup20_PDHLiquidityGrab => 67m,
            SetupType.Setup21_PDLLiquidityGrab => 65m,
            SetupType.Setup22_PDOBounce => 60m,
            SetupType.Setup23_InsideBarExplosion => 66m,
            SetupType.Setup24_EngulfingBreakout => 63m,
            SetupType.Setup25_BTST => 68m,
            SetupType.Setup26_MonthlyOpenReversal => 70m,
            SetupType.Setup27_QuarterlyExpiryBeast => 60m,
            _ => 65m
        };
    }
}
