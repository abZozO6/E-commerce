using System;
using Ecommerce.API.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.API.Extensions;

/// <summary>
/// Registers and eagerly validates the API's CORS policy.
/// </summary>
public static class CorsServiceCollectionExtensions
{
    public static IServiceCollection AddConfiguredCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var corsSection = configuration.GetSection(CorsSettings.SectionName);
        var corsSettings = corsSection.Get<CorsSettings>() ?? new CorsSettings();
        var allowedOrigins = corsSettings.Validate();

        services.Configure<CorsSettings>(corsSection);

        services.AddCors(options =>
        {
            options.AddPolicy(CorsSettings.PolicyName, policy =>
            {
                policy.WithOrigins(allowedOrigins)
                      .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                      .WithHeaders("Authorization", "Content-Type", "Accept")
                      .WithExposedHeaders("Retry-After");
            });
        });

        return services;
    }
}
