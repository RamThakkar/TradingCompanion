using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Runs daily before market open (8:45 AM IST).
/// Calculates technical indicators from stored candle data and prepares DailyData for today's session.
/// 
/// Flow:
/// 1. Get yesterday's daily candle from DB
/// 2. Calculate EMA20, ATR14, ADX14, RSI14 from historical daily candles
/// 3. Calculate VWAP from yesterday's intraday candles
/// 4. Set PDH/PDL/PDO/PDC (Previous Day High/Low/Open/Close)
/// 5. Store as DailyData for today
/// 6. Cache VIX value
/// </summary>
public class DailyDataFetcherJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<DailyDataFetcherJob> _logger;

    public DailyDataFetcherJob(
        IUnitOfWork unitOfWork,
        ITechnicalIndicatorService indicatorService,
        IRedisCacheService cacheService,
        ILogger<DailyDataFetcherJob> logger)
    {
        _unitOfWork = unitOfWork;
        _indicatorService = indicatorService;
        _cacheService = cacheService;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        _logger.LogInformation("Daily Data Fetcher started at {Time}", DateTime.Now);

        try
        {
            var symbols = await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                await CalculateDailyDataAsync(symbol);
            }

            _logger.LogInformation("Daily Data Fetcher completed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Daily Data Fetcher failed");
            throw;
        }
    }

    private async Task CalculateDailyDataAsync(Symbol symbol)
    {
        try
        {
            var today = DateTime.UtcNow.Date;

            // Check if we already have today's data
            var existing = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.Code);
            if (existing != null && existing.Date == today)
            {
                _logger.LogDebug("DailyData already exists for {Symbol} on {Date:yyyy-MM-dd}", symbol.Code, today);
                return;
            }

            // Get last 50 daily candles for indicator calculation
            var dailyCandles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbol.Code, TimeFrame.Daily, 50);

            if (dailyCandles.Count < 20)
            {
                _logger.LogWarning("Not enough daily candles for {Symbol} ({Count}). Need at least 20.",
                    symbol.Code, dailyCandles.Count);
                return;
            }

            // Yesterday's candle = most recent COMPLETED daily candle (NOT today's partial)
            // CandleBackfillJob may have created today's candle already, so filter it out
            var yesterday = dailyCandles
                .Where(c => c.Timestamp.Date < today)
                .OrderByDescending(c => c.Timestamp)
                .FirstOrDefault();

            if (yesterday == null)
            {
                _logger.LogWarning("No yesterday candle found for {Symbol}. Skipping.", symbol.Code);
                return;
            }

            var yesterdayCandle = yesterday;

            // Get yesterday's intraday candles for VWAP calculation
            var yesterdayStart = yesterdayCandle.Timestamp.Date.AddHours(3).AddMinutes(45); // 9:15 IST = 3:45 UTC
            var yesterdayEnd = yesterdayCandle.Timestamp.Date.AddHours(10); // 15:30 IST = 10:00 UTC
            var intradayCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
                symbol.Code, TimeFrame.FifteenMinute, yesterdayStart, yesterdayEnd);

            // Calculate indicators
            var ema20 = _indicatorService.CalculateEMA(dailyCandles, 20);
            var atr14 = _indicatorService.CalculateATR(dailyCandles, 14);
            var adx14 = _indicatorService.CalculateADX(dailyCandles, 14);
            var rsi14 = _indicatorService.CalculateRSI(dailyCandles, 14);
            var vwap = intradayCandles.Any()
                ? _indicatorService.CalculateVWAP(intradayCandles)
                : yesterdayCandle.Close;

            // Calculate EMA50 if enough data
            var ema50 = dailyCandles.Count >= 50
                ? _indicatorService.CalculateEMA(dailyCandles, 50)
                : ema20;

            // Get monthly/quarterly open
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var quarterMonth = ((today.Month - 1) / 3) * 3 + 1;
            var quarterStart = new DateTime(today.Year, quarterMonth, 1);

            var monthlyOpen = dailyCandles
                .FirstOrDefault(c => c.Timestamp >= monthStart)?.Open ?? yesterdayCandle.Open;
            var quarterlyOpen = dailyCandles
                .FirstOrDefault(c => c.Timestamp >= quarterStart)?.Open ?? yesterdayCandle.Open;

            // Create DailyData for today
            var dailyData = new DailyData
            {
                SymbolId = symbol.Id,
                Date = today,
                Open = yesterdayCandle.Open,
                High = yesterdayCandle.High,
                Low = yesterdayCandle.Low,
                Close = yesterdayCandle.Close,
                Volume = yesterdayCandle.Volume,
                EMA20 = ema20,
                EMA50 = ema50,
                ATR14 = atr14,
                ADX14 = adx14,
                RSI14 = rsi14,
                VWAP = vwap,
                PDH = yesterdayCandle.High,
                PDL = yesterdayCandle.Low,
                PDO = yesterdayCandle.Open,
                PDC = yesterdayCandle.Close,
                MonthlyOpen = monthlyOpen,
                QuarterlyOpen = quarterlyOpen,
                CreatedAt = DateTime.UtcNow
            };

            await _unitOfWork.DailyDataRepository.AddAsync(dailyData);
            await _unitOfWork.SaveChangesAsync();

            // Cache for fast access during live trading
            await _cacheService.SetDailyDataAsync(symbol.Code, dailyData);

            // Clear stale PDC cache so tick handler picks up fresh value
            await _cacheService.RemoveAsync($"pdc:{symbol.Code}");

            // Also store VIX value for this symbol's daily data (from cache)
            try
            {
                var vixValue = await _cacheService.GetVIXAsync();
                if (vixValue != null && vixValue > 0)
                {
                    var existingVix = await _unitOfWork.VIXRepository.GetByDateAsync(today);
                    if (existingVix == null)
                    {
                        var vixEntry = new Domain.Entities.IndiaVIX
                        {
                            Date = today,
                            Open = vixValue.Value,
                            High = vixValue.Value,
                            Low = vixValue.Value,
                            Close = vixValue.Value,
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };
                        await _unitOfWork.Repository<Domain.Entities.IndiaVIX>().AddAsync(vixEntry);
                        await _unitOfWork.SaveChangesAsync();
                        _logger.LogInformation("VIX stored for {Date}: {VIX:F2}", today, vixValue.Value);
                    }
                }
            }
            catch (Exception vixEx)
            {
                _logger.LogDebug(vixEx, "Could not store VIX for today — may already exist or no VIX data");
            }

            _logger.LogInformation(
                "DailyData created for {Symbol}: EMA20={EMA:F2}, ATR={ATR:F2}, ADX={ADX:F2}, RSI={RSI:F2}",
                symbol.Code, ema20, atr14, adx14, rsi14);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating daily data for {Symbol}", symbol.Code);
        }
    }
}
