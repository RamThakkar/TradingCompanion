using FluentValidation;
using TradingCompanion.API.DTOs.Requests;

namespace TradingCompanion.API.DTOs.Validators;

/// <summary>
/// Validates CreateTradeRequest before it reaches the controller.
/// Registered automatically via AddValidatorsFromAssembly.
/// </summary>
public class CreateTradeRequestValidator : AbstractValidator<CreateTradeRequest>
{
    private static readonly string[] ValidDirections = { "Long", "Short" };
    private static readonly string[] ValidSymbols = { "NIFTY", "BANKNIFTY", "SENSEX" };

    public CreateTradeRequestValidator()
    {
        RuleFor(x => x.Symbol)
            .NotEmpty().WithMessage("Symbol is required")
            .Must(s => ValidSymbols.Contains(s.ToUpper()))
            .WithMessage("Symbol must be one of: NIFTY, BANKNIFTY, SENSEX");

        RuleFor(x => x.Direction)
            .NotEmpty().WithMessage("Direction is required")
            .Must(d => ValidDirections.Contains(d))
            .WithMessage("Direction must be 'Long' or 'Short'");

        RuleFor(x => x.EntryPrice)
            .GreaterThan(0).WithMessage("Entry price must be greater than 0");

        RuleFor(x => x.StopLoss)
            .GreaterThan(0).WithMessage("Stop loss must be greater than 0");

        RuleFor(x => x.Target1)
            .GreaterThan(0).WithMessage("Target 1 must be greater than 0");

        RuleFor(x => x.Target2)
            .GreaterThan(0).WithMessage("Target 2 must be greater than 0");

        RuleFor(x => x.Quantity)
            .GreaterThan(0).WithMessage("Quantity must be at least 1");

        // Business rule: SL must be on the correct side of entry
        RuleFor(x => x)
            .Must(x => x.Direction == "Long"
                ? x.StopLoss < x.EntryPrice
                : x.StopLoss > x.EntryPrice)
            .WithMessage("Stop loss must be below entry for Long, above entry for Short")
            .When(x => x.EntryPrice > 0 && x.StopLoss > 0);

        // Business rule: T1 must be on the correct side of entry
        RuleFor(x => x)
            .Must(x => x.Direction == "Long"
                ? x.Target1 > x.EntryPrice
                : x.Target1 < x.EntryPrice)
            .WithMessage("Target 1 must be above entry for Long, below entry for Short")
            .When(x => x.EntryPrice > 0 && x.Target1 > 0);
    }
}

/// <summary>
/// Validates UpdateTradeRequest.
/// </summary>
public class UpdateTradeRequestValidator : AbstractValidator<UpdateTradeRequest>
{
    private static readonly string[] ValidStatuses = { "Open", "Closed", "SLHit", "T1Hit", "T2Hit", "ManuallyClosed" };

    public UpdateTradeRequestValidator()
    {
        RuleFor(x => x.Status)
            .Must(s => s == null || ValidStatuses.Contains(s))
            .WithMessage($"Status must be one of: {string.Join(", ", ValidStatuses)}");

        RuleFor(x => x.ExitPrice)
            .GreaterThan(0).WithMessage("Exit price must be greater than 0")
            .When(x => x.ExitPrice.HasValue);
    }
}
