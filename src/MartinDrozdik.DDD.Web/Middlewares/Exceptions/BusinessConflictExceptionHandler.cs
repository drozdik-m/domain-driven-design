using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Middlewares.Exceptions;

/// <summary>
/// Answers 409 Conflict for a <see cref="BusinessConflictException"/>
/// and for a <see cref="DbUpdateConcurrencyException"/> anywhere in the <see cref="Exception.InnerException"/> chain.
/// </summary>
/// <param name="environment">The host environment.</param>
/// <param name="logger">The logger for handled exceptions.</param>
public class BusinessConflictExceptionHandler(
    IHostEnvironment environment,
    ILogger<BusinessConflictExceptionHandler> logger) : ExceptionHandler(environment)
{
    /// <summary>
    /// Gets the <see cref="BusinessConflictException"/> that <paramref name="exception"/> means, if any.
    /// </summary>
    /// <param name="exception">The handled exception.</param>
    /// <returns>
    /// <paramref name="exception"/> itself when it is a <see cref="BusinessConflictException"/>;
    /// a new one wrapping the <see cref="DbUpdateConcurrencyException"/> found in the chain;
    /// otherwise <see langword="null"/>.
    /// </returns>
    public static BusinessConflictException? ToConflictException(Exception exception)
    {
        if (exception is BusinessConflictException conflictException)
        {
            return conflictException;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException concurrencyException)
            {
                return new BusinessConflictException(ExceptionMessages.ConcurrencyConflictDetail, concurrencyException)
                {
                    Code = ErrorCodes.Conflict,
                };
            }
        }

        return null;
    }

    /// <inheritdoc />
    public override async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var conflictException = ToConflictException(exception);
        if (conflictException is null)
        {
            return false;
        }

        return await WriteResponseAndLogAsync(
            logger,
            httpContext,
            exception,
            TypedResults.Problem(
                detail: GetExceptionDetail(conflictException),
                statusCode: StatusCodes.Status409Conflict,
                title: ExceptionMessages.ConflictTitle,
                extensions: GetExtensionDataWithDetails(conflictException)));
    }
}
