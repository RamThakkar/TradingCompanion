using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Configurations;

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Category)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(e => e.Action)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(e => e.Details)
            .HasMaxLength(4000);

        builder.Property(e => e.SymbolCode)
            .HasMaxLength(20);

        builder.Property(e => e.Severity)
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue("Info");

        builder.Property(e => e.Source)
            .HasMaxLength(100);

        builder.Property(e => e.CorrelationId)
            .HasMaxLength(50);

        // Indexes for querying
        builder.HasIndex(e => e.Category)
            .HasDatabaseName("IX_AuditLog_Category");

        builder.HasIndex(e => e.CreatedAt)
            .HasDatabaseName("IX_AuditLog_CreatedAt");

        builder.HasIndex(e => new { e.Category, e.SymbolCode, e.CreatedAt })
            .HasDatabaseName("IX_AuditLog_Category_Symbol_Date");
    }
}
