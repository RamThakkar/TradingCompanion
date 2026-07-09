using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class TradeJournalConfiguration : IEntityTypeConfiguration<TradeJournal>
{
    public void Configure(EntityTypeBuilder<TradeJournal> builder)
    {
        builder.ToTable("TradeJournals");

        builder.HasKey(e => e.Id);

        // Trade details
        builder.Property(e => e.Direction)
            .HasMaxLength(10)
            .IsRequired();

        builder.Property(e => e.EntryPrice).HasPrecision(18, 4);
        builder.Property(e => e.StopLoss).HasPrecision(18, 4);
        builder.Property(e => e.Target1).HasPrecision(18, 4);
        builder.Property(e => e.Target2).HasPrecision(18, 4);
        builder.Property(e => e.ExitPrice).HasPrecision(18, 4);

        // P&L
        builder.Property(e => e.ProfitPoints).HasPrecision(18, 4);
        builder.Property(e => e.ProfitAmount).HasPrecision(18, 4);
        builder.Property(e => e.RiskRewardAchieved).HasPrecision(10, 2);

        // Text fields
        builder.Property(e => e.SetupUsed).HasMaxLength(50);
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.UserId).HasMaxLength(100);

        // Indexes
        builder.HasIndex(e => new { e.SymbolId, e.EntryTime })
            .HasDatabaseName("IX_Trade_Symbol_EntryTime");

        builder.HasIndex(e => e.Status)
            .HasDatabaseName("IX_Trade_Status");

        builder.HasIndex(e => new { e.SymbolId, e.Status })
            .HasDatabaseName("IX_Trade_Symbol_Status");

        // Relationships
        builder.HasOne(e => e.Symbol)
            .WithMany(s => s.Trades)
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);

        // Trade → Signal (optional) — configured in SignalConfiguration
    }
}
