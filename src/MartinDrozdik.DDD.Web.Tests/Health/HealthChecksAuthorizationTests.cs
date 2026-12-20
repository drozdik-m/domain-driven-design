using System.Net;
using MartinDrozdik.DDD.Web.Health;
using MartinDrozdik.DDD.Web.Middlewares;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MartinDrozdik.DDD.Web.Tests.Health;

/// <summary>
/// Verifies the health check endpoints under a fallback policy that requires sign-in, as orchestrator probes carry no credentials.
/// </summary>
public class HealthChecksAuthorizationTests
{
    public static TheoryData<string> HealthEndpoints => ["/health", "/health/live", "/health/ready"];

    [Theory]
    [MemberData(nameof(HealthEndpoints))]
    public async Task UseAppMiddlewares_lets_anonymous_probes_reach_health_checks(string endpoint)
    {
        // Arrange
        await using var app = await StartDenyByDefaultAppAsync(web => web.UseAppMiddlewares());
        using var client = app.GetTestClient();

        // Act
        using var response = await client.GetAsync(endpoint, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UseAppMiddlewares_still_protects_other_endpoints()
    {
        // Arrange
        await using var app = await StartDenyByDefaultAppAsync(web => web.UseAppMiddlewares());
        using var client = app.GetTestClient();

        // Act
        using var response = await client.GetAsync("/secret", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(HealthEndpoints))]
    public async Task UseAppMiddlewares_protects_health_checks_when_anonymous_access_is_turned_off(string endpoint)
    {
        // Arrange
        var options = WebApplicationOptions.Default with { AnonymousHealthChecks = false };
        await using var app = await StartDenyByDefaultAppAsync(web => web.UseAppMiddlewares(options));
        using var client = app.GetTestClient();

        // Act
        using var response = await client.GetAsync(endpoint, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(HealthEndpoints))]
    public async Task MapAppHealthChecks_returns_the_group_so_conventions_reach_every_endpoint(string endpoint)
    {
        // Arrange
        await using var app = await StartDenyByDefaultAppAsync(web => web.MapAppHealthChecks().AllowAnonymous());
        using var client = app.GetTestClient();

        // Act
        using var response = await client.GetAsync(endpoint, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(HealthEndpoints))]
    public async Task MapAppHealthChecks_alone_leaves_the_fallback_policy_in_charge(string endpoint)
    {
        // Arrange
        await using var app = await StartDenyByDefaultAppAsync(web => web.MapAppHealthChecks());
        using var client = app.GetTestClient();

        // Act
        using var response = await client.GetAsync(endpoint, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Starts an app whose fallback policy requires an authenticated user, with <c>/secret</c> as an ordinary endpoint.
    /// </summary>
    /// <param name="mapHealthChecks">Maps the health checks, the part under test.</param>
    /// <returns>The started app.</returns>
    private static async Task<WebApplication> StartDenyByDefaultAppAsync(Action<WebApplication> mapHealthChecks)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAppErrorHandling();
        builder.AddAppHealthChecks();
        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options => options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            });
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        var app = builder.Build();
        mapHealthChecks(app);
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/secret", () => "Secret");

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
