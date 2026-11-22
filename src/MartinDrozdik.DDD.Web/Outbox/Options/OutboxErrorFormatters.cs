namespace MartinDrozdik.DDD.Web.Outbox.Options;

/// <summary>
/// Ready-made values for <see cref="OutboxOptions{TDbContext}.ErrorFormatter"/>.
/// </summary>
/// <example>
/// <code>
/// builder.AddOutbox&lt;AppDbContext&gt;(
///     options =>
///     {
///         if (builder.Environment.IsDevelopment())
///         {
///             options.ErrorFormatter = OutboxErrorFormatters.FormatFullSensitiveDetail;
///         }
///     },
///     config => config.WithMessage&lt;InvoiceDraftedMessage, InvoiceDraftedMessageHandler&gt;());
/// </code>
/// </example>
public static class OutboxErrorFormatters
{
    /// <summary>
    /// Writes the full name of the exception's type and its message. The default.
    /// </summary>
    /// <remarks>
    /// Leaves out the stack trace and inner exceptions.
    /// The message itself can still carry a secret, when a handler or a library puts one there.
    /// </remarks>
    /// <param name="exception">The exception that prevented delivery.</param>
    /// <returns>For example <c>System.InvalidOperationException: The SMTP server refused the connection</c>.</returns>
    public static string FormatTypeAndMessage(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return $"{exception.GetType().FullName}: {exception.Message}";
    }

    /// <summary>
    /// Writes the whole exception: type, message, stack trace and every inner exception.
    /// </summary>
    /// <remarks>
    /// Meant for development and testing or prod if the developer knows what he is doing.
    /// Anyone with access to the table or a backup can read the stack traces, and any secret an inner exception carries, such as a signed URL or a connection string.
    /// Dead letters keep it forever. Do not use it in production.
    /// </remarks>
    /// <param name="exception">The exception that prevented delivery.</param>
    /// <returns><see cref="Exception.ToString"/> of the exception.</returns>
    public static string FormatFullSensitiveDetail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.ToString();
    }
}
