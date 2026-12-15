using System.Reflection;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Ecommerce.API.Extensions;

public static class SwaggerServiceCollectionExtensions
{
    public const string BearerSchemeId = "Bearer";

    public static IServiceCollection AddConfiguredSwagger(this IServiceCollection services)
    {
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Ecommerce API",
                Version = "v1",
                Description = "RESTful Ecommerce Backend API with JWT Bearer authentication, role-based authorization, rate limiting, and RFC 7807 ProblemDetails error responses."
            });

            var bearerScheme = new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Description = "Enter your JWT Bearer token (without the 'Bearer ' prefix).",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = BearerSchemeId
                }
            };

            options.AddSecurityDefinition(BearerSchemeId, bearerScheme);
            options.OperationFilter<AuthorizeOperationFilter>();

            IncludeXmlCommentsIfExists(options, Assembly.GetExecutingAssembly());
            IncludeXmlCommentsIfExists(options, typeof(LoginDto).Assembly);
        });

        return services;
    }

    private static void IncludeXmlCommentsIfExists(SwaggerGenOptions options, Assembly assembly)
    {
        var xmlFile = $"{assembly.GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);

        if (File.Exists(xmlPath))
        {
            options.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
        }
    }

    private sealed class AuthorizeOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAllowAnonymous>().Any())
                return;

            var authorizeAttributes = metadata.OfType<IAuthorizeData>().ToList();
            if (authorizeAttributes.Count == 0)
                return;

            var requiredRoles = authorizeAttributes
                .Where(a => !string.IsNullOrWhiteSpace(a.Roles))
                .SelectMany(a => a.Roles!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var authNote = requiredRoles.Count > 0
                ? $"Requires authenticated JWT Bearer token with role: {string.Join(", ", requiredRoles)}."
                : "Requires an authenticated JWT Bearer token.";

            operation.Description = string.IsNullOrWhiteSpace(operation.Description)
                ? authNote
                : $"{operation.Description}\n\n**Authorization:** {authNote}";

            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = BearerSchemeId
                    }
                }] = Array.Empty<string>()
            });

            operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Unauthorized" });
            if (requiredRoles.Count > 0)
            {
                operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Forbidden" });
            }
        }
    }
}
