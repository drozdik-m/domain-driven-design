namespace MartinDrozdik.DDD.Web.Middlewares.Exceptions;

/// <summary>
/// English messages used by the exception handlers when building problem details.
/// </summary>
internal static class ExceptionMessages
{
    /// <summary>
    /// Title of a problem details response describing a general error.
    /// </summary>
    public const string ExceptionTitle = "An error occurred while processing the request.";

    /// <summary>
    /// Title of a problem details response describing a validation error.
    /// </summary>
    public const string ValidationExceptionTitle = "A validation error occurred while processing the request.";

    /// <summary>
    /// General and safe message for unexpected exceptions. Used in production and other non-development environments.
    /// </summary>
    public const string UnexpectedExceptionDetail = "An unexpected server error occurred.";

    /// <summary>
    /// Title of a problem details response describing a conflict with the current state.
    /// </summary>
    public const string ConflictTitle = "The request conflicts with the current state of the item.";

    /// <summary>
    /// Detail of a problem details response sent when a save lost a concurrency check.
    /// </summary>
    public const string ConcurrencyConflictDetail = "The item was changed or deleted since it was read. Reload it and try again.";

    /// <summary>
    /// Title of a problem details response sent when the database cannot be reached.
    /// </summary>
    public const string DatabaseUnavailableTitle = "The service is temporarily unavailable.";

    /// <summary>
    /// Detail of a problem details response sent when the database cannot be reached.
    /// </summary>
    public const string DatabaseUnavailableDetail = "A temporary database failure stopped the request. Try again in a moment.";
}
