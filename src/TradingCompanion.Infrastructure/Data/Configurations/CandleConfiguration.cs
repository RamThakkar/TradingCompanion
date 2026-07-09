using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class CandleConfiguration : IEntityTypeConfiguration<Candle>
{
    public void Configure(EntityTypeBuilder<Candle> builder)
    {
        builder.ToTable("Candles");

        builder.HasKey(e => e.Id);

        // OHLCV precision
        builder.Property(e => e.Open).HasPrecision(18, 4);
        builder.Property(e => e.High).HasPrecision(18, 4);
        builder.Property(e => e.Low).HasPrecision(18, 4);
        builder.Property(e => e.Close).HasPrecision(18, 4);
        builder.Property(e => e.Volume).HasPrecision(18, 0);

        // Ignore derived (computed) properties — NOT stored in DB
        builder.Ignore(e => e.Range);
        builder.Ignore(e => e.Body);
        builder.Ignore(e => e.UpperWick);
        builder.Ignore(e => e.LowerWick);
        builder.Ignore(e => e.WickRatio);
        builder.Ignore(e => e.BodyRatio);
        builder.Ignore(e => e.IsBullish);
        builder.Ignore(e => e.IsBearish);
        builder.Ignore(e => e.IsDoji);
        builder.Ignore(e => e.IsPinbar);
        builder.Ignore(e => e.IsStrongBullish);
        builder.Ignore(e => e.IsStrongBearish);
        builder.Ignore(e => e.Strength);

        // Composite unique index: prevents duplicate candles
        builder.HasIndex(e => new { e.SymbolId, e.TimeFrame, e.Timestamp })
            .IsUnique()
            .HasDatabaseName("IX_Candle_Symbol_TimeFrame_Timestamp");

        // Additional index for fast time-range queries
        builder.HasIndex(e => new { e.SymbolId, e.TimeFrame, e.Timestamp })
            .HasDatabaseName("IX_Candle_Query");

        // Relationship
        builder.HasOne(e => e.Symbol)
            .WithMany(s => s.Candles)
            .HasForeignKey(e => e.SymbolId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
