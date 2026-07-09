namespace TradingCompanion.BuildingBlocks.Common;

/// <summary>
/// Base entity with audit fields. All domain entities inherit from this.
/// Provides: Id, CreatedAt, UpdatedAt, IsActive.
/// </summary>
public abstract class BaseEntity
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Base entity with soft delete support.
/// </summary>
public abstract class SoftDeletableEntity : BaseEntity
{
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}
