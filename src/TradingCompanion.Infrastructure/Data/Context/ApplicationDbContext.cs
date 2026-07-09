using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Context;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // ===== DB SETS =====
    public DbSet<Symbol> Symbols { get; set; } = null!;
    public DbSet<Candle> Candles { get; set; } = null!;
    public DbSet<DailyData> DailyData { get; set; } = null!;
    public DbSet<Signal> Signals { get; set; } = null!;
    public DbSet<TradeJournal> TradeJournals { get; set; } = null!;
    public DbSet<RegimeLog> RegimeLogs { get; set; } = null!;
    public DbSet<IndiaVIX> IndiaVIX { get; set; } = null!;
    public DbSet<SetupAccuracy> SetupAccuracies { get; set; } = null!;
    public DbSet<PerformanceDaily> PerformanceDaily { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ===== SYMBOL CONFIGURATION =====
        modelBuilder.Entity<Symbol>(entity =>
        {
            entity.HasIndex(e => e.Code).IsUnique();
            entity.Property(e => e.Code).HasMaxLength(20).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(50).IsRequired();
            entity.Property(e => e.LotSize).HasPrecision(18, 4);
            entity.Property(e => e.TickSize).HasPrecision(18, 4);
        });

        // ===== CANDLE CONFIGURATION =====
        modelBuilder.Entity<Candle>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.TimeFrame, e.Timestamp })
                  .IsUnique()
                  .HasDatabaseName("IX_Candle_Symbol_TimeFrame_Timestamp");

            entity.Property(e => e.Open).HasPrecision(18, 4);
            entity.Property(e => e.High).HasPrecision(18, 4);
            entity.Property(e => e.Low).HasPrecision(18, 4);
            entity.Property(e => e.Close).HasPrecision(18, 4);
            entity.Property(e => e.Volume).HasPrecision(18, 0);

            entity.HasOne(e => e.Symbol)
                  .WithMany(s => s.Candles)
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== DAILY DATA CONFIGURATION =====
        modelBuilder.Entity<DailyData>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.Date })
                  .IsUnique()
                  .HasDatabaseName("IX_DailyData_Symbol_Date");

            entity.Property(e => e.Open).HasPrecision(18, 4);
            entity.Property(e => e.High).HasPrecision(18, 4);
            entity.Property(e => e.Low).HasPrecision(18, 4);
            entity.Property(e => e.Close).HasPrecision(18, 4);
            entity.Property(e => e.Volume).HasPrecision(18, 0);
            entity.Property(e => e.EMA20).HasPrecision(18, 4);
            entity.Property(e => e.ATR14).HasPrecision(18, 4);
            entity.Property(e => e.ADX14).HasPrecision(18, 4);
            entity.Property(e => e.RSI14).HasPrecision(18, 4);
            entity.Property(e => e.VWAP).HasPrecision(18, 4);
            entity.Property(e => e.PDH).HasPrecision(18, 4);
            entity.Property(e => e.PDL).HasPrecision(18, 4);
            entity.Property(e => e.PDO).HasPrecision(18, 4);
            entity.Property(e => e.PDC).HasPrecision(18, 4);
            entity.Property(e => e.MonthlyOpen).HasPrecision(18, 4);
            entity.Property(e => e.QuarterlyOpen).HasPrecision(18, 4);

            entity.HasOne(e => e.Symbol)
                  .WithMany(s => s.DailyData)
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== SIGNAL CONFIGURATION =====
        modelBuilder.Entity<Signal>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.GeneratedAt });
            entity.Property(e => e.EntryPrice).HasPrecision(18, 4);
            entity.Property(e => e.StopLoss).HasPrecision(18, 4);
            entity.Property(e => e.Target1).HasPrecision(18, 4);
            entity.Property(e => e.Target2).HasPrecision(18, 4);
            entity.Property(e => e.RiskRewardRatio).HasPrecision(10, 2);
            entity.Property(e => e.ConfidenceScore).HasPrecision(10, 2);
            entity.Property(e => e.ProbabilityScore).HasPrecision(10, 2);
            entity.Property(e => e.Reason).HasMaxLength(500);

            entity.HasOne(e => e.Symbol)
                  .WithMany(s => s.Signals)
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== TRADE JOURNAL CONFIGURATION =====
        modelBuilder.Entity<TradeJournal>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.EntryTime });
            entity.HasIndex(e => e.Status);
            entity.Property(e => e.Direction).HasMaxLength(10).IsRequired();
            entity.Property(e => e.EntryPrice).HasPrecision(18, 4);
            entity.Property(e => e.StopLoss).HasPrecision(18, 4);
            entity.Property(e => e.Target1).HasPrecision(18, 4);
            entity.Property(e => e.Target2).HasPrecision(18, 4);
            entity.Property(e => e.ExitPrice).HasPrecision(18, 4);
            entity.Property(e => e.ProfitPoints).HasPrecision(18, 4);
            entity.Property(e => e.SetupUsed).HasMaxLength(50);
            entity.Property(e => e.Notes).HasMaxLength(500);

            entity.HasOne(e => e.Symbol)
                  .WithMany(s => s.Trades)
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== REGIME LOG CONFIGURATION =====
        modelBuilder.Entity<RegimeLog>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.RegimeDate })
                  .IsUnique()
                  .HasDatabaseName("IX_RegimeLog_Symbol_Date");

            entity.Property(e => e.MonthlyRangePercent).HasPrecision(10, 2);
            entity.Property(e => e.ADXValue).HasPrecision(10, 2);

            entity.HasOne(e => e.Symbol)
                  .WithMany(s => s.RegimeLogs)
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== INDIA VIX CONFIGURATION =====
        modelBuilder.Entity<IndiaVIX>(entity =>
        {
            entity.HasIndex(e => e.Date).IsUnique();
            entity.Property(e => e.Open).HasPrecision(18, 4);
            entity.Property(e => e.High).HasPrecision(18, 4);
            entity.Property(e => e.Low).HasPrecision(18, 4);
            entity.Property(e => e.Close).HasPrecision(18, 4);
        });

        // ===== SETUP ACCURACY CONFIGURATION =====
        modelBuilder.Entity<SetupAccuracy>(entity =>
        {
            entity.HasIndex(e => new { e.SetupType, e.WindowMonths })
                  .IsUnique()
                  .HasDatabaseName("IX_SetupAccuracy_Setup_Window");

            entity.Property(e => e.SetupType).HasMaxLength(50).IsRequired();
            entity.Property(e => e.WinRate).HasPrecision(10, 2);
            entity.Property(e => e.AvgRiskReward).HasPrecision(10, 2);
        });

        // ===== PERFORMANCE DAILY CONFIGURATION =====
        modelBuilder.Entity<PerformanceDaily>(entity =>
        {
            entity.HasIndex(e => new { e.SymbolId, e.TradeDate })
                  .IsUnique()
                  .HasDatabaseName("IX_PerformanceDaily_Symbol_Date");

            entity.Property(e => e.WinRate).HasPrecision(10, 2);
            entity.Property(e => e.AvgRiskReward).HasPrecision(10, 2);

            entity.HasOne(e => e.Symbol)
                  .WithMany()
                  .HasForeignKey(e => e.SymbolId)
                  .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
