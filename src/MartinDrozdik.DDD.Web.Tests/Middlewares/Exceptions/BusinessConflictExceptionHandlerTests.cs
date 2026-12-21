using System.Text.Json;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Testing.Logging;
using MartinDrozdik.DDD.Web.Middlewares;
using MartinDrozdik.DDD.Web.Middlewares.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Tests.Middlewares.Exceptions;

public class BusinessConflictExceptionHandlerTests
{
    private const string EfMessage = "The database operation was expected to affect 1 row(s), but actually affected 0 row(s).";

    [Fact]
    public async Task Business_conflict_is_answered_with_409_and_its_own_message()
    {
        // Arrange
        var logger = new TestLogger();
        var handler = CreateHandler(logger);
        var context = CreateTestContext();
        var exception = new BusinessConflictException("The invoice was already issued.")
        {
            Code = "InvoiceAlreadyIssued",
            Details = [new ExceptionDetail("Number", "2026-001")],
        };

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);

        var problemDetails = await ReadProblemDetailsAsync(context);
        Assert.Multiple(
            () => Assert.Equal(409, problemDetails.Status),
            () => Assert.Equal("The request conflicts with the current state of the item.", problemDetails.Title),
            () => Assert.Equal("The invoice was already issued.", problemDetails.Detail),
            () => Assert.Equal("InvoiceAlreadyIssued", ReadString(problemDetails, "code")),
            () => Assert.True(problemDetails.Extensions.ContainsKey("number")),
            () => Assert.Equal(LogLevel.Warning, logger.Last.Level),
            () => Assert.Same(exception, logger.Last.Exception));
    }

    [Fact]
    public async Task Ef_concurrency_exception_is_answered_with_409_and_the_conflict_code()
    {
        // Arrange
        var logger = new TestLogger();
        var handler = CreateHandler(logger);
        var context = CreateTestContext();
        var exception = new DbUpdateConcurrencyException(EfMessage);

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);

        var body = await ReadBodyAsync(context);
        var problemDetails = await ReadProblemDetailsAsync(context);
        Assert.Multiple(
            () => Assert.Equal("The item was changed or deleted since it was read. Reload it and try again.", problemDetails.Detail),
            () => Assert.Equal(ErrorCodes.Conflict.Key, ReadString(problemDetails, "code")),
            () => Assert.DoesNotContain(EfMessage, body, StringComparison.Ordinal),
            () => Assert.Same(exception, logger.Last.Exception));
    }

    [Fact]
    public async Task Wrapped_ef_concurrency_exception_is_answered_with_409()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();
        var exception = new InvalidOperationException("Unit of work failed", new DbUpdateConcurrencyException(EfMessage));

        // Act
        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
    }

    [Fact]
    public async Task Other_database_update_exception_is_left_to_the_next_handler()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();

        // Act
        var handled = await handler.TryHandleAsync(context, new DbUpdateException("Unique index violated"), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task Business_rule_exception_is_left_to_the_next_handler()
    {
        // Arrange
        var handler = CreateHandler(new TestLogger());
        var context = CreateTestContext();

        // Act
        var handled = await handler.TryHandleAsync(context, new BusinessRuleException("Not a conflict"), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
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
        Assert.True(handlers.IndexOf(typeof(BusinessConflictExceptionHandler)) >= 0);
        Assert.True(handlers.IndexOf(typeof(BusinessConflictExceptionHandler)) < handlers.IndexOf(typeof(GlobalExceptionHandler)));
    }

    private static BusinessConflictExceptionHandler CreateHandler(TestLogger logger)
    {
        return new BusinessConflictExceptionHandler(CreateTestEnvironment(), logger.For<BusinessConflictExceptionHandler>());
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

        context.Request.Method = HttpMethods.Put;
        context.Request.Path = "/test";
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static TestHostingEnvironment CreateTestEnvironment()
    {
        return new TestHostingEnvironment
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Production,
            ApplicationName = nameof(BusinessConflictExceptionHandlerTests),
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

    private static async Task<ProblemDetails> ReadProblemDetailsAsync(HttpContext context)
    {
        var problemDetails = JsonSerializer.Deserialize<ProblemDetails>(await ReadBodyAsync(context), JsonSerializerOptions.Web);
        Assert.NotNull(problemDetails);
        return problemDetails;
    }

    private static string? ReadString(ProblemDetails problemDetails, string key)
        => problemDetails.Extensions.TryGetValue(key, out var value) && value is JsonElement { ValueKind: JsonValueKind.String } element
            ? element.GetString()
            : null;

    private sealed class TestHostingEnvironment : IHostEnvironment
    {
        public required string EnvironmentName { get; set; }

        public required string ApplicationName { get; set; }

        public required string ContentRootPath { get; set; }

        public required IFileProvider ContentRootFileProvider { get; set; }
    }
}
