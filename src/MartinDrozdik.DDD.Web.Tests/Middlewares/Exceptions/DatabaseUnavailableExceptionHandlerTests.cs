using System.Data.Common;
using System.Text.Json;
using MartinDrozdik.DDD.Testing.Logging;
using MartinDrozdik.DDD.Web.Middlewares;
using MartinDrozdik.DDD.Web.Middlewares.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Tests.Middlewares.Exceptions;

public class DatabaseUnavailableExceptionHandlerTests
{
    private const string Secret = "Login failed for user 'sa' on server db-prod-01";

    [Fact]
    public async Task Exhausted_retries_are_answered_with_503_and_a_retry_hint()
    {
        // Arrange
        var logger = new TestLogger();
        var handler = CreateHandler(logger);
        var context = CreateTestContext();
        var exception = new RetryLimitExceededException("Retries exhausted", new TransientDbException());

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("5", context.Response.Headers.RetryAfter.ToString());
        Assert.Equal(LogLevel.Error, logger.Last.Level);
        Assert.Same(exception, logger.Last.Exception);
    }

    [Fact]
    public async Task Transient_database_exception_is_left_to_the_next_handler()
    {
        // Arrange
        // Npgsql marks deadlocks and serialization failures as transient: concurrency conflicts, not an unreachable database
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();
        var exception = new InvalidOperationException("Query failed", new TransientDbException());

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Retry-After"));
    }

    [Fact]
    public async Task Database_exception_no_detector_recognizes_is_left_to_the_next_handler()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();

        // Act
        var handled = await handler.TryHandleAsync(context, new PermanentDbException(), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Retry-After"));
    }

    [Fact]
    public async Task Registered_detector_recognizes_a_provider_specific_exception()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger(), new PermanentDbExceptionDetector());
        var context = CreateTestContext();
        var exception = new InvalidOperationException("Query failed", new PermanentDbException());

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Fact]
    public async Task Production_response_hides_the_message_of_the_database_exception()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();
        var exception = new RetryLimitExceededException("Retries exhausted", new TransientDbException(Secret));

        // Act
        await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        var body = await ReadBodyAsync(context);
        var problemDetails = JsonSerializer.Deserialize<ProblemDetails>(body, JsonSerializerOptions.Web);
        Assert.NotNull(problemDetails);
        Assert.Equal("A temporary database failure stopped the request. Try again in a moment.", problemDetails.Detail);
        Assert.DoesNotContain(Secret, body, StringComparison.Ordinal);
    }

    [Fact]
    public void AddAppErrorHandling_runs_the_handler_before_the_catch_all()
    {
        // Arrange
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IHostEnvironment>(CreateTestEnvironment())
            .AddAppErrorHandling();

        // Act
        var handlers = services.BuildServiceProvider().GetServices<IExceptionHandler>().Select(handler => handler.GetType()).ToList();

        // Assert
        Assert.True(handlers.IndexOf(typeof(DatabaseUnavailableExceptionHandler)) >= 0);
        Assert.True(handlers.IndexOf(typeof(DatabaseUnavailableExceptionHandler)) < handlers.IndexOf(typeof(GlobalExceptionHandler)));
    }

    [Fact]
    public void AddDatabaseUnavailableDetector_registers_the_detector_once()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddDatabaseUnavailableDetector<PermanentDbExceptionDetector>()
            .AddDatabaseUnavailableDetector<PermanentDbExceptionDetector>();

        // Assert
        var detector = Assert.Single(services.BuildServiceProvider().GetServices<IDatabaseUnavailableDetector>());
        Assert.IsType<PermanentDbExceptionDetector>(detector);
    }

    private static DatabaseUnavailableExceptionHandler CreateHandler(TestLogger logger, params IDatabaseUnavailableDetector[] detectors)
    {
        return new DatabaseUnavailableExceptionHandler(
            CreateTestEnvironment(),
            detectors,
            logger.For<DatabaseUnavailableExceptionHandler>());
    }

    private static DefaultHttpContext CreateTestContext()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddLogging()
                .AddProblemDetails()
                .BuildServiceProvider(),
        };

        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/test";
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static TestHostingEnvironment CreateTestEnvironment()
    {
        return new TestHostingEnvironment
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Production,
            ApplicationName = nameof(DatabaseUnavailableExceptionHandlerTests),
            ContentRootPath = AppContext.BaseDirectory,
            ContentRootFileProvider = new NullFileProvider(),
        };
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, leaveOpen: true);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    private sealed class TransientDbException(string message = "Connection refused") : DbException(message)
    {
        public override bool IsTransient => true;
    }

    private sealed class PermanentDbException() : DbException("Provider-specific connection failure");

    private sealed class PermanentDbExceptionDetector : IDatabaseUnavailableDetector
    {
        public bool IsUnavailable(Exception exception) => exception is PermanentDbException;
    }

    private sealed class TestHostingEnvironment : IHostEnvironment
    {
        public required string EnvironmentName { get; set; }

        public required string ApplicationName { get; set; }

        public required string ContentRootPath { get; set; }

        public required IFileProvider ContentRootFileProvider { get; set; }
    }
}
