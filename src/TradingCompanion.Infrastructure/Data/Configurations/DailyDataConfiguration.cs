using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class DailyDataConfiguration : IEntityTypeConfiguration<DailyData>
{
    public void Configure(EntityTypeBuilder<DailyData> builder)
    {
        builder.ToTable("DailyData");

        builder.HasKey(e => e.Id);

        // OHLCV
        builder.Property(e => e.Open).HasPrecision(18, 4);
        builder.Property(e => e.High).HasPrecision(18, 4);
        builder.Property(e => e.Low).HasPrecision(18, 4);
        builder.Property(e => e.Close).HasPrecision(18, 4);
        builder.Property(e => e.Volume).HasPrecision(18, 0);

        // Technical indicators
        builder.Property(e => e.EMA20).HasPrecision(18, 4);
        builder.Property(e => e.EMA50).HasPrecision(18, 4);
        builder.Property(e => e.ATR14).HasPrecision(18, 4);
        builder.Property(e => e.ADX14).HasPrecision(18, 4);
        builder.Property(e => e.RSI14).HasPrecision(18, 4);
        builder.Property(e => e.VWAP).HasPrecision(18, 4);

        // Previous day levels
        builder.Property(e => e.PDH).HasPrecision(18, 4);
        builder.Property(e => e.PDL).HasPrecision(18, 4);
        builder.Property(e => e.PDO).HasPrecision(18, 4);
        builder.Property(e => e.PDC).HasPrecision(18, 4);

        // Monthly/Quarterly
        builder.Property(e => e.MonthlyOpen).HasPrecision(18, 4);
        builder.Property(e => e.QuarterlyOpen).HasPrecision(18, 4);

        // Ignore derived properties
        builder.Ignore(e => e.DayRange);
        builder.Ignore(e => e.IsBullishDay);
        builder.Ignore(e => e.IsBearishDay);

        // Indexes
        builder.HasIndex(e => new { e.SymbolId, e.Date })
            .IsUnique()
            .HasDatabaseName("IX_DailyData_Symbol_Date");

        // Relationship
        builder.HasOne(e => e.Symbol)
            .WithMany(s => s.DailyData)
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
