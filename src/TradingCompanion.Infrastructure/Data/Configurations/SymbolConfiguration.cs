using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class SymbolConfiguration : IEntityTypeConfiguration<Symbol>
{
    public void Configure(EntityTypeBuilder<Symbol> builder)
    {
        builder.ToTable("Symbols");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Code)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.Name)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(e => e.AngelOneToken)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.Exchange)
            .HasMaxLength(10)
            .IsRequired()
            .HasDefaultValue("NSE");

        builder.Property(e => e.LotSize)
            .HasPrecision(18, 4);

        builder.Property(e => e.TickSize)
            .HasPrecision(18, 4);

        // Indexes
        builder.HasIndex(e => e.Code)
            .IsUnique()
            .HasDatabaseName("IX_Symbol_Code");

        builder.HasIndex(e => e.AngelOneToken)
            .IsUnique()
            .HasDatabaseName("IX_Symbol_AngelOneToken");
    }
}
