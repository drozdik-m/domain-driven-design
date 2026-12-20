using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Middlewares.Exceptions;

/// <summary>
/// Answers 503 Service Unavailable with a <c>Retry-After</c> header when the database cannot be reached,
/// instead of the 500 of <see cref="GlobalExceptionHandler"/>.
/// <para>
/// It looks at the exception and every <see cref="Exception.InnerException"/> and recognizes:
/// <list type="bullet">
/// <item><see cref="RetryLimitExceededException"/>: the execution strategy of EF Core gave up retrying.</item>
/// <item>Anything a registered <see cref="IDatabaseUnavailableDetector"/> recognizes.</item>
/// </list>
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// <see cref="DbException.IsTransient"/> is deliberately ignored.
/// Which errors mean "unreachable" depends on the provider, so each application lists them in a detector.
/// </para>
/// <para>
/// Exception handlers run in registration order, so this one is registered before <see cref="GlobalExceptionHandler"/>.
/// </para>
/// </remarks>
/// <param name="environment">The host environment, which decides how much of the exception the response carries.</param>
/// <param name="detectors">The registered detectors, asked for every exception in the chain.</param>
/// <param name="logger">The logger the handled response is logged to.</param>
public class DatabaseUnavailableExceptionHandler(
    IHostEnvironment environment,
    IEnumerable<IDatabaseUnavailableDetector> detectors,
    ILogger<DatabaseUnavailableExceptionHandler> logger) : ExceptionHandler(environment)
{
    /// <summary>
    /// The seconds a client should wait before trying again, sent in the <c>Retry-After</c> header.
    /// </summary>
    public const int RetryAfterSeconds = 5;

    private readonly IDatabaseUnavailableDetector[] detectors = [.. detectors];

    /// <inheritdoc />
    public override async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (!IsDatabaseUnavailable(exception))
        {
            return false;
        }

        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        return await WriteResponseAndLogAsync(
            logger,
            httpContext,
            exception,
            TypedResults.Problem(
                detail: ExceptionMessages.DatabaseUnavailableDetail,
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: ExceptionMessages.DatabaseUnavailableTitle,
                extensions: GetExtensionDataWithDetails(exception)));
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, or one it wraps, means the database cannot be reached.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns><see langword="true"/> when the database cannot be reached.</returns>
    public bool IsDatabaseUnavailable(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var unavailable = current is RetryLimitExceededException
                || detectors.Any(detector => detector.IsUnavailable(current));

            if (unavailable)
            {
                return true;
            }
        }

        return false;
    }
}
