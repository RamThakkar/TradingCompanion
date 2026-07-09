using Microsoft.Extensions.Logging;
using TradingCompanion.Infrastructure.External.AngelOne;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

public class TOTPRefreshJob
{
    private readonly AngelOneAuthService _authService;
    private readonly ILogger<TOTPRefreshJob> _logger;

    public TOTPRefreshJob(
        AngelOneAuthService authService,
        ILogger<TOTPRefreshJob> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        var totp = _authService.GenerateTOTP();
        var remainingSeconds = _authService.GetRemainingSeconds();

        _logger.LogInformation("Current TOTP generated (expires in {RemainingSeconds}s)", remainingSeconds);
        await Task.CompletedTask;
    }
}
