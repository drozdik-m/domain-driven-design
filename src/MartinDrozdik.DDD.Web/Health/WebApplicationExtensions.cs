using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace MartinDrozdik.DDD.Web.Health;

/// <summary>
/// Extensions for <see cref="IEndpointRouteBuilder"/>.
/// </summary>
public static class WebApplicationExtensions
{
    /// <summary>
    /// Default health check endpoint path prefix.
    /// </summary>
    public const string HealthPathPrefix = "/health";

    /// <summary>
    /// The request-timeout policy <see cref="HostApplicationBuilderExtensions.AddAppHealthChecks"/> registers
    /// and <see cref="MapAppHealthChecks"/> puts on the health check endpoints.
    /// </summary>
    public const string HealthChecksTimeoutPolicy = "HealthChecks";

    /// <summary>
    /// Maps default health check endpoints for liveness and readiness probes.
    /// </summary>
    /// <remarks>
    /// <para><strong>Liveness endpoint (/health/live):</strong> Checks if the app process is responsive. Only includes checks tagged with "live". If this fails, the orchestrator should restart the app.</para>
    /// <para><strong>Readiness endpoint (/health/ready):</strong> Checks if the app is ready to serve traffic. Includes checks tagged with "ready". If this fails, the orchestrator should remove the app from load balancing but NOT restart it.</para>
    /// <para><strong>General health endpoint (/health):</strong> Runs ALL health checks. Useful for overall status monitoring and dashboards.</para>
    /// <para>
    /// Probes carry no credentials, so an app that requires sign-in by default should call <c>AllowAnonymous()</c> on the returned group.
    /// </para>
    /// </remarks>
    /// <param name="endpoints">The <see cref="IEndpointRouteBuilder"/> to map the endpoints to.</param>
    /// <returns>The group holding the health check endpoints, to add conventions such as <c>AllowAnonymous()</c> to.</returns>
    public static RouteGroupBuilder MapAppHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        var healthChecks = endpoints.MapGroup(string.Empty);
        healthChecks
            .WithRequestTimeout(HealthChecksTimeoutPolicy);

        // Liveness probe: Is the app alive? (restart if fails)
        // Only checks tagged with "live" - should be simple and not check dependencies
        healthChecks.MapHealthChecks(
            "/health/live",
            new() { Predicate = static r => r.Tags.Contains("live"), });

        // Readiness probe: Is the app ready to serve traffic? (remove from load balancer if fails)
        // Checks tagged with "ready" - includes dependency checks (DB, cache, APIs, etc.)
        healthChecks.MapHealthChecks(
            "/health/ready",
            new() { Predicate = static r => r.Tags.Contains("ready"), });

        // General health endpoint: All health checks (both "live" and "ready")
        // Useful for monitoring dashboards and overall application health status
        healthChecks.MapHealthChecks(HealthPathPrefix);

        return healthChecks;
    }
}
