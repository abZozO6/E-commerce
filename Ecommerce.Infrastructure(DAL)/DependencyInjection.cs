using System.Linq;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Ecommerce.Infrastructure_DAL_.Data;
using Ecommerce.Infrastructure_DAL_.Providers;
using Ecommerce.Infrastructure_DAL_.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ecommerce.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers infrastructure services, repositories, and gated payment provider bindings.
    /// </summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddScoped<IDbConnectionFactory, DbConnectionFactory>();

        RegisterPaymentProvider(services, configuration, environment);

        services.AddScoped<IAddressRepository, AddressRepository>();
        services.AddScoped<IBrandRepository, BrandRepository>();
        services.AddScoped<ICartItemRepository, CartItemRepository>();
        services.AddScoped<ICartRepository, CartRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<IInventoryTransactionRepository, InventoryTransactionRepository>();
        services.AddScoped<IOrderItemRepository, OrderItemRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IOrderStatusAuditRepository, OrderStatusAuditRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IPaymentStatusAuditRepository, PaymentStatusAuditRepository>();
        services.AddScoped<IProductImageRepository, ProductImageRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IProductReviewRepository, ProductReviewRepository>();
        services.AddScoped<IProductSpecificationRepository, ProductSpecificationRepository>();
        services.AddScoped<IUserRepository, UserRepository>();

        return services;
    }

    private static void RegisterPaymentProvider(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var section = configuration.GetSection(SimulatedPaymentOptions.SectionName);
        var useSimulator = bool.TryParse(
            section[nameof(SimulatedPaymentOptions.UseSimulator)],
            out var parsedUseSimulator) && parsedUseSimulator;
        var webhookSecret = section[nameof(SimulatedPaymentOptions.WebhookSecret)] ?? string.Empty;

        var isDevOrTest = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var hasCustomProvider = services.Any(d => d.ServiceType == typeof(IPaymentProvider));

        if (isDevOrTest)
        {
            if (useSimulator)
            {
                var options = new SimulatedPaymentOptions
                {
                    UseSimulator = true,
                    WebhookSecret = webhookSecret
                };
                options.Validate();

                services.Configure<SimulatedPaymentOptions>(opt =>
                {
                    opt.UseSimulator = true;
                    opt.WebhookSecret = options.WebhookSecret;
                });
                services.AddScoped<IPaymentProvider, SimulatedPaymentProvider>();
                return;
            }

            if (!hasCustomProvider)
            {
                throw new InvalidOperationException(
                    "No IPaymentProvider is registered. In Development/Testing, either register a real IPaymentProvider or set PaymentProvider:UseSimulator=true with PaymentProvider:WebhookSecret.");
            }

            return;
        }

        if (useSimulator)
        {
            throw new InvalidOperationException(
                "SimulatedPaymentProvider cannot be enabled outside Development or Testing environments.");
        }

        if (!hasCustomProvider)
        {
            throw new InvalidOperationException(
                "No production IPaymentProvider is configured for non-Development environment. Register a real payment provider implementation before calling AddInfrastructure.");
        }
    }
}
