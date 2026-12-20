using MartinDrozdik.DDD.Errors;

namespace MartinDrozdik.DDD.Exceptions;

/// <summary>
/// Represents errors that occured within business rules.
/// </summary>
public class BusinessRuleException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessRuleException"/> class.
    /// </summary>
    public BusinessRuleException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessRuleException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BusinessRuleException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BusinessRuleException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">Inner exception if any.</param>
    public BusinessRuleException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Gets the code type of the underlying error, if any.
    /// </summary>
    public ErrorCode? Code { get; init; }

    /// <summary>
    /// Gets the details of the business rule violation.
    /// </summary>
    public IEnumerable<ExceptionDetail> Details { get; init; } = [];

    /// <summary>
    /// Gets <see cref="Details"/> in dictionary form.
    /// </summary>
    public IDictionary<string, string[]> DetailsDictionary
    {
        get
        {
            var dictionary = new Dictionary<string, string[]>();
            foreach (var detail in Details)
            {
                if (dictionary.TryGetValue(detail.Key, out var existingValues))
                {
                    dictionary[detail.Key] = [.. existingValues, detail.Value];
                }
                else
                {
                    dictionary[detail.Key] = [detail.Value];
                }
            }

            return dictionary;
        }
    }
}
