using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Infrastructure.Data.Context;

/// <summary>
/// EF Core DbContext for TradingCompanion.
/// All entity configurations are in separate IEntityTypeConfiguration classes
/// under Data/Configurations/ — loaded via ApplyConfigurationsFromAssembly.
/// </summary>
public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // ===== DB SETS =====
    public DbSet<Symbol> Symbols { get; set; } = null!;
    public DbSet<Candle> Candles { get; set; } = null!;
    public DbSet<DailyData> DailyData { get; set; } = null!;
    public DbSet<Signal> Signals { get; set; } = null!;
    public DbSet<TradeJournal> TradeJournals { get; set; } = null!;
    public DbSet<RegimeLog> RegimeLogs { get; set; } = null!;
    public DbSet<IndiaVIX> IndiaVIX { get; set; } = null!;
    public DbSet<SetupAccuracy> SetupAccuracies { get; set; } = null!;
    public DbSet<PerformanceDaily> PerformanceDaily { get; set; } = null!;
    public DbSet<BackfillProgress> BackfillProgress { get; set; } = null!;
    public DbSet<AuditLog> AuditLogs { get; set; } = null!;
    public DbSet<PreMoveAlertRecord> PreMoveAlertRecords { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Load all IEntityTypeConfiguration<T> classes from this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }

    /// <summary>
    /// Auto-set CreatedAt/UpdatedAt on save.
    /// </summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = DateTime.UtcNow;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = DateTime.UtcNow;
                    break;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
