using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class SignalConfiguration : IEntityTypeConfiguration<Signal>
{
    public void Configure(EntityTypeBuilder<Signal> builder)
    {
        builder.ToTable("Signals");

        builder.HasKey(e => e.Id);

        // Price levels
        builder.Property(e => e.EntryPrice).HasPrecision(18, 4);
        builder.Property(e => e.StopLoss).HasPrecision(18, 4);
        builder.Property(e => e.Target1).HasPrecision(18, 4);
        builder.Property(e => e.Target2).HasPrecision(18, 4);

        // Scores
        builder.Property(e => e.RiskRewardRatio).HasPrecision(10, 2);
        builder.Property(e => e.ConfidenceScore).HasPrecision(10, 2);
        builder.Property(e => e.ProbabilityScore).HasPrecision(10, 2);

        // Text fields
        builder.Property(e => e.Reason).HasMaxLength(500);
        builder.Property(e => e.CandlePattern).HasMaxLength(100);

        // Indexes
        builder.HasIndex(e => new { e.SymbolId, e.GeneratedAt })
            .HasDatabaseName("IX_Signal_Symbol_GeneratedAt");

        builder.HasIndex(e => new { e.SymbolId, e.IsTaken, e.ExpiresAt })
            .HasDatabaseName("IX_Signal_Active");

        // Relationships
        builder.HasOne(e => e.Symbol)
            .WithMany(s => s.Signals)
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);

        // Signal → Trade (one-to-one optional)
        builder.HasOne(e => e.Trade)
            .WithOne(t => t.Signal)
            .HasForeignKey<TradeJournal>(t => t.SignalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
