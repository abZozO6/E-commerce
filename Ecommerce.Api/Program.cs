
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

using Ecommerce.API.Extensions;
using Ecommerce.API.Health;
using Ecommerce.API.Middleware;
using Ecommerce.API.Options;
using Ecommerce.API.Serialization;
using Ecommerce.Application_BAL_;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Ecommerce.Infrastructure;
using Ecommerce.Infrastructure_DAL_.BackgroundServices;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// --------------------------------------------------
// Controllers and Swagger
// --------------------------------------------------

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddConfiguredSwagger();

// --------------------------------------------------
// Exception Handling
// --------------------------------------------------

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// --------------------------------------------------
// CORS
// --------------------------------------------------

builder.Services.AddConfiguredCors(builder.Configuration);

// --------------------------------------------------
// Application and Infrastructure
// --------------------------------------------------

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

// --------------------------------------------------
// Payment Expiration Background Service
// --------------------------------------------------

builder.Services.AddHostedService<PaymentExpirationService>();

// --------------------------------------------------
// Health Checks & Forwarded Headers
// --------------------------------------------------

builder.Services.AddHealthChecks()
    .AddCheck<SqlConnectionHealthCheck>("database");

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownProxies.Clear();
    options.KnownNetworks.Clear();
    options.ForwardLimit = 1;

    var knownProxies = builder.Configuration
        .GetSection("ForwardedHeaders:KnownProxies")
        .Get<string[]>() ?? [];

    foreach (var proxy in knownProxies)
    {
        if (!string.IsNullOrWhiteSpace(proxy) && IPAddress.TryParse(proxy.Trim(), out var ip))
            options.KnownProxies.Add(ip);
    }

    var knownNetworks = builder.Configuration
        .GetSection("ForwardedHeaders:KnownNetworks")
        .Get<string[]>() ?? [];

    foreach (var cidr in knownNetworks)
    {
        if (string.IsNullOrWhiteSpace(cidr))
            continue;

        var parts = cidr.Trim().Split('/', 2);
        if (parts.Length == 2 &&
            IPAddress.TryParse(parts[0], out var prefix) &&
            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var prefixLen))
        {
            options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(prefix, prefixLen));
        }
    }
});

// --------------------------------------------------
// Rate Limiting
// --------------------------------------------------

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Global limit: 100 requests per minute per IP.
    options.GlobalLimiter =
        PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            var ip = httpContext.Connection.RemoteIpAddress?.ToString()
                     ?? "unknown";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: ip,
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 100,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });

    // Login: 5 requests per minute per IP.
    options.AddPolicy("Login", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString()
                 ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ip,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    // Register: 3 requests per 10 minutes per IP.
    options.AddPolicy("Register", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString()
                 ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ip,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    // Response when a rate limit is exceeded.
    options.OnRejected = async (context, cancellationToken) =>
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(
                MetadataName.RetryAfter,
                out var retryAfter))
        {
            response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds)
                    .ToString(CultureInfo.InvariantCulture);
        }

        var problemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = "Too many requests. Please try again later.",
            Instance = context.HttpContext.Request.Path,
            Type = "https://tools.ietf.org/html/rfc6585#section-4"
        };

        await response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    };

    options.AddPolicy("CouponValidation", httpContext =>
    RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: httpContext.User.TryGetAuthenticatedUserId(out var couponUserId)
            ? $"coupon:user:{couponUserId}"
            : $"coupon:ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));

});

// --------------------------------------------------
// JWT Authentication Configuration
// --------------------------------------------------

var jwtSettings = builder.Configuration
    .GetSection(JwtSettings.SectionName)
    .Get<JwtSettings>()
    ?? throw new InvalidOperationException("JWT settings are missing.");

jwtSettings.Validate();

var signingKey = new SymmetricSecurityKey(
    Encoding.UTF8.GetBytes(jwtSettings.Key));

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme =
        JwtBearerDefaults.AuthenticationScheme;

    options.DefaultChallengeScheme =
        JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = signingKey,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],

        ValidateIssuer = true,
        ValidIssuer = jwtSettings.Issuer,

        ValidateAudience = true,
        ValidAudience = jwtSettings.Audience,

        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),

        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role
    };

    // Revalidate user account status and database role on every request (AUTH-01).
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var userIdValue = context.Principal?
                .FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (!long.TryParse(userIdValue, out var userId) ||
                userId <= 0)
            {
                context.Fail("Invalid user identity.");
                return;
            }

            var userRepository = context.HttpContext.RequestServices
                .GetRequiredService<IUserRepository>();

            var logger = context.HttpContext.RequestServices
                .GetService<ILoggerFactory>()?
                .CreateLogger("Ecommerce.Security.Authentication");

            Ecommerce.Core.Entities.User? user;
            try
            {
                user = await userRepository.GetByIdAsync(userId, context.HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                logger?.LogError(
                    ex,
                    "Database error while validating authentication token for user {UserId}.",
                    userId);
                context.Fail("An error occurred while validating user credentials.");
                return;
            }

            if (user is null || !user.IsActive || user.IsDeleted)
            {
                context.Fail("User account is inactive or unavailable.");
                return;
            }

            // Canonicalize and validate database role
            var rawRole = user.Role?.Trim();
            string canonicalRole;

            if (string.Equals(rawRole, "Admin", StringComparison.OrdinalIgnoreCase))
            {
                canonicalRole = "Admin";
            }
            else if (string.Equals(rawRole, "Customer", StringComparison.OrdinalIgnoreCase))
            {
                canonicalRole = "Customer";
            }
            else
            {
                logger?.LogWarning(
                    "Authentication rejected for user {UserId}: unrecognized or invalid database role '{Role}'.",
                    userId,
                    user.Role);

                if (context.Principal?.Identities != null)
                {
                    foreach (var identity in context.Principal.Identities)
                    {
                        var roleType = !string.IsNullOrWhiteSpace(identity.RoleClaimType)
                            ? identity.RoleClaimType
                            : ClaimTypes.Role;

                        var toRemove = identity.Claims
                            .Where(c => c.Type == roleType ||
                                        c.Type == ClaimTypes.Role ||
                                        c.Type == "role" ||
                                        c.Type == "roles" ||
                                        c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role")
                            .ToList();

                        foreach (var c in toRemove)
                        {
                            identity.RemoveClaim(c);
                        }
                    }
                }

                context.Fail("User account role is invalid.");
                return;
            }

            // Replace stale JWT role claims with fresh database role
            var identities = context.Principal?.Identities.OfType<ClaimsIdentity>().ToList();
            if (identities == null || identities.Count == 0)
            {
                context.Fail("Invalid user identity.");
                return;
            }

            bool staleRoleDetected = false;

            foreach (var identity in identities)
            {
                var roleClaimType = !string.IsNullOrWhiteSpace(identity.RoleClaimType)
                    ? identity.RoleClaimType
                    : ClaimTypes.Role;

                var existingRoleClaims = identity.Claims
                    .Where(c => c.Type == roleClaimType ||
                                c.Type == ClaimTypes.Role ||
                                c.Type == "role" ||
                                c.Type == "roles" ||
                                c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role")
                    .ToList();

                if (existingRoleClaims.Any(c => !string.Equals(c.Value, canonicalRole, StringComparison.Ordinal)))
                {
                    staleRoleDetected = true;
                }

                foreach (var claim in existingRoleClaims)
                {
                    identity.RemoveClaim(claim);
                }

                identity.AddClaim(new Claim(roleClaimType, canonicalRole));
            }

            if (staleRoleDetected)
            {
                logger?.LogWarning(
                    "Security: Stale role claim replaced for user {UserId}. Fresh database role '{Role}' applied.",
                    userId,
                    canonicalRole);
            }
        }
    };
});

// --------------------------------------------------
// Build Application
// --------------------------------------------------

var app = builder.Build();

// Global Exception Handling
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// --------------------------------------------------
// Middleware Pipeline
// --------------------------------------------------

app.UseForwardedHeaders();

app.UseHttpsRedirection();

app.UseRouting();

app.UseCors(CorsSettings.PolicyName);

// Authentication must run before rate limiting so user-partitioned policies (e.g. CouponValidation) see httpContext.User.
app.UseAuthentication();

app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

app.Run();

public partial class Program { }
