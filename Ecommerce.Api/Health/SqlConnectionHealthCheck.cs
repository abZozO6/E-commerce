using Dapper;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Ecommerce.API.Health;

/// <summary>
/// Lightweight database readiness check executing <c>SELECT 1</c> against SQL Server.
/// </summary>
public sealed class SqlConnectionHealthCheck : IHealthCheck
{
    private readonly IDbConnectionFactory _connectionFactory;

    public SqlConnectionHealthCheck(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = _connectionFactory.CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await connection.ExecuteScalarAsync<int>(
                new CommandDefinition("SELECT 1;", cancellationToken: cancellationToken));

            return HealthCheckResult.Healthy("SQL Server connection succeeded.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("SQL Server health check failed.", ex);
        }
    }
}
