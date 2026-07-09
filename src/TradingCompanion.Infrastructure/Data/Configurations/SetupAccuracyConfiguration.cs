using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class SetupAccuracyConfiguration : IEntityTypeConfiguration<SetupAccuracy>
{
    public void Configure(EntityTypeBuilder<SetupAccuracy> builder)
    {
        builder.ToTable("SetupAccuracies");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.SetupType)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(e => e.WinRate).HasPrecision(10, 2);
        builder.Property(e => e.AvgRiskReward).HasPrecision(10, 2);

        // Composite unique: one accuracy record per setup per window
        builder.HasIndex(e => new { e.SetupType, e.WindowMonths })
            .IsUnique()
            .HasDatabaseName("IX_SetupAccuracy_Setup_Window");
    }
}
