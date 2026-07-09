using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class PerformanceDailyConfiguration : IEntityTypeConfiguration<PerformanceDaily>
{
    public void Configure(EntityTypeBuilder<PerformanceDaily> builder)
    {
        builder.ToTable("PerformanceDaily");

        builder.HasKey(e => e.Id);

        // P&L fields precision
        builder.Property(e => e.TotalProfitPoints).HasPrecision(18, 4);
        builder.Property(e => e.TotalLossPoints).HasPrecision(18, 4);
        builder.Property(e => e.NetProfitPoints).HasPrecision(18, 4);
        builder.Property(e => e.WinRate).HasPrecision(10, 2);
        builder.Property(e => e.AvgRiskReward).HasPrecision(10, 2);

        // Composite unique: one record per symbol per day
        builder.HasIndex(e => new { e.SymbolId, e.TradeDate })
            .IsUnique()
            .HasDatabaseName("IX_PerformanceDaily_Symbol_Date");

        // Relationship
        builder.HasOne(e => e.Symbol)
            .WithMany()
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
