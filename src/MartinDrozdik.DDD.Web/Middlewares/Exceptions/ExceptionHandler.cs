using System.Diagnostics;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;
using MartinDrozdik.DDD.Web.Tests.Middlewares;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MartinDrozdik.DDD.Web.Middlewares.Exceptions;

/// <summary>
/// Base class for exception handlers.
/// </summary>
/// <param name="environment">The host environment.</param>
public abstract class ExceptionHandler(IHostEnvironment environment) : IExceptionHandler
{
    /// <summary>
    /// The problem details member carrying <see cref="BusinessRuleException.Code"/>.
    /// </summary>
    public const string CodeExtension = "code";

    /// <inheritdoc />
    public abstract ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="result"/> to the response and then logs it.
    /// <para>
    /// The log level follows the <see cref="RequestLogging.LogResponseInformation"/> method.
    /// </para>
    /// </summary>
    /// <remarks>
    /// The result is written <em>before</em> logging so that the logged status code is the one the client actually receives.
    /// </remarks>
    /// <param name="logger">Target logger.</param>
    /// <param name="httpContext">The context the <paramref name="result"/> is written to.</param>
    /// <param name="exception">The handled exception, logged alongside the response.</param>
    /// <param name="result">The response to write.</param>
    /// <returns><see langword="true"/>, as the exception has been handled.</returns>
    protected static async ValueTask<bool> WriteResponseAndLogAsync(
        ILogger logger,
        HttpContext httpContext,
        Exception exception,
        IResult result)
    {
        await result.ExecuteAsync(httpContext);

        RequestLogging.LogResponseInformation(logger, httpContext, exception);

        return true;
    }

    /// <summary>
    /// Construct extension data for error response.
    /// Includes trace identifier.
    /// </summary>
    /// <returns>Dictionary of key-value data related to the request.</returns>
    protected static IDictionary<string, object?> GetExtensionData()
    {
        var traceId = Activity.Current?.TraceId;

        var extensionData = new Dictionary<string, object?>();
        if (traceId is not null)
        {
            extensionData["traceId"] = traceId.ToString();
        }

        return extensionData;
    }

    /// <summary>
    /// Construct extension data for error response.
    /// Includes trace identifier and, for a <see cref="BusinessRuleException"/> that has one, its <see cref="BusinessRuleException.Code"/>
    /// as <see cref="CodeExtension"/>.
    /// </summary>
    /// <param name="exception">The exception the response is about, if any.</param>
    /// <returns>Dictionary of key-value data related to the request and the <paramref name="exception"/>'s code.</returns>
    protected static IDictionary<string, object?> GetExtensionData(Exception? exception)
    {
        var extensionData = GetExtensionData();
        if (exception is BusinessRuleException { Code: { } code })
        {
            extensionData[CodeExtension] = code.Key;
        }

        return extensionData;
    }

    /// <summary>
    /// Gets error detail. Includes full exception message.
    /// </summary>
    /// <param name="exception">The exception to get detail from.</param>
    /// <returns>Error detail string.</returns>
    protected static string GetExceptionDetail(Exception exception)
    {
        return exception.Message;
    }

    /// <summary>
    /// Gets error detail that is safe to send to a client.
    /// <para>
    /// The message of a <see cref="BusinessRuleException"/> is domain text written for the client, so it is returned in every environment.
    /// The message of any other exception can carry internals (database or driver text, file paths),
    /// so it is returned only in Development.
    /// Other environments get a generic text.
    /// </para>
    /// </summary>
    /// <param name="exception">The exception to get detail from.</param>
    /// <returns>Error detail string.</returns>
    protected string GetSafeExceptionDetail(Exception exception)
    {
        return exception is BusinessRuleException || environment.IsDevelopment()
            ? exception.Message
            : ExceptionMessages.UnexpectedExceptionDetail;
    }

    /// <summary>
    /// Construct extension data for error response.
    /// Includes the code and the business details if the exception is: <see cref="BusinessRuleException"/>.
    /// </summary>
    /// <param name="exception">The exception to get details from, if any.</param>
    /// <returns>Dictionary of key-value data related to the request and the <paramref name="exception"/>.</returns>
    protected IDictionary<string, object?> GetExtensionDataWithDetails(Exception? exception)
    {
        var extensionData = GetExtensionData(exception);

        // Try get details from BusinessRuleException
        var detailsDictionary = exception switch
        {
            BusinessRuleException businessRuleException => businessRuleException.DetailsDictionary,
            _ => new Dictionary<string, string[]>(),
        };

        foreach (var (key, value) in detailsDictionary)
        {
            var updatedKey = key.FirstToLower();
            if (extensionData.ContainsKey(updatedKey))
            {
                extensionData[updatedKey + Guid.NewGuid().ToString()] = value;
            }
            else
            {
                extensionData[updatedKey] = value;
            }
        }

        // In development environment, also add exception message
        if (exception is not null && environment.IsDevelopment())
        {
            extensionData["exception"] = exception.ToString();
        }

        return extensionData;
    }
}
