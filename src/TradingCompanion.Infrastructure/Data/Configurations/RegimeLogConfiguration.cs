using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class RegimeLogConfiguration : IEntityTypeConfiguration<RegimeLog>
{
    public void Configure(EntityTypeBuilder<RegimeLog> builder)
    {
        builder.ToTable("RegimeLogs");

        builder.HasKey(e => e.Id);

        // Scorecard details
        builder.Property(e => e.MonthlyRangePercent).HasPrecision(10, 2);
        builder.Property(e => e.ADXValue).HasPrecision(10, 2);
        builder.Property(e => e.EMAPercentage).HasPrecision(10, 2);
        builder.Property(e => e.VIXAverage).HasPrecision(10, 2);

        // Indexes
        builder.HasIndex(e => new { e.SymbolId, e.RegimeDate })
            .IsUnique()
            .HasDatabaseName("IX_RegimeLog_Symbol_Date");

        builder.HasIndex(e => new { e.SymbolId, e.IsActive })
            .HasDatabaseName("IX_RegimeLog_Symbol_Active");

        // Relationship
        builder.HasOne(e => e.Symbol)
            .WithMany(s => s.RegimeLogs)
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
