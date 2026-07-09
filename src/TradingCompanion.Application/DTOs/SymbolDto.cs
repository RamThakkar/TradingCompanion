namespace TradingCompanion.Application.DTOs;

/// <summary>
/// Symbol response DTO.
/// </summary>
public class SymbolDto
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public decimal LotSize { get; set; }
    public decimal TickSize { get; set; }
    public bool IsActive { get; set; }
}
