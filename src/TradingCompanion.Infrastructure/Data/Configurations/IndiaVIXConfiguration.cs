using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class IndiaVIXConfiguration : IEntityTypeConfiguration<IndiaVIX>
{
    public void Configure(EntityTypeBuilder<IndiaVIX> builder)
    {
        builder.ToTable("IndiaVIX");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Open).HasPrecision(18, 4);
        builder.Property(e => e.High).HasPrecision(18, 4);
        builder.Property(e => e.Low).HasPrecision(18, 4);
        builder.Property(e => e.Close).HasPrecision(18, 4);

        // Unique date
        builder.HasIndex(e => e.Date)
            .IsUnique()
            .HasDatabaseName("IX_IndiaVIX_Date");
    }
}
