using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class BackfillProgressConfiguration : IEntityTypeConfiguration<BackfillProgress>
{
    public void Configure(EntityTypeBuilder<BackfillProgress> builder)
    {
        builder.ToTable("BackfillProgress");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.LastError).HasMaxLength(500);

        // Composite unique: one progress record per symbol per timeframe
        builder.HasIndex(e => new { e.SymbolId, e.TimeFrame })
            .IsUnique()
            .HasDatabaseName("IX_BackfillProgress_Symbol_TimeFrame");

        // Relationship
        builder.HasOne(e => e.Symbol)
            .WithMany()
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
