using Microsoft.Extensions.DependencyInjection;

namespace TradingCompanion.Application.DependencyInjection;

/// <summary>
/// Registers Application layer services: AutoMapper profiles.
/// Called from Program.cs: builder.Services.AddApplicationServices();
/// </summary>
public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // Register all AutoMapper profiles in this assembly
        services.AddAutoMapper(typeof(ApplicationServiceCollectionExtensions).Assembly);

        return services;
    }
}
