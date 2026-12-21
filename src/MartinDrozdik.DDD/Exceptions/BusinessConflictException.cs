namespace MartinDrozdik.DDD.Exceptions;

/// <summary>
/// Represents errors that occured within business rules where the request conflicts with the current state of something,
/// for example a change made by someone else since it was read.
/// </summary>
public class BusinessConflictException : BusinessRuleException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessConflictException"/> class.
    /// </summary>
    public BusinessConflictException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessConflictException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BusinessConflictException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessConflictException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">Inner exception if any.</param>
    public BusinessConflictException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
