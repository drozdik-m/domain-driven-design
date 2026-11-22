using MartinDrozdik.DDD.Web.Outbox.Options;
using Microsoft.EntityFrameworkCore;

namespace MartinDrozdik.DDD.Web.Tests.Outbox;

/// <summary>
/// Verifies what each ready-made error formatter writes to the outbox table.
/// </summary>
public class OutboxErrorFormattersTests
{
    [Fact]
    public void FormatTypeAndMessage_writes_the_type_and_message_without_the_stack_trace_or_inner_exceptions()
    {
        // Arrange
        var exception = Thrown(new InvalidOperationException("Delivery failed.", new HttpRequestException("https://storage.example/blob?sig=secret")));

        // Act
        var error = OutboxErrorFormatters.FormatTypeAndMessage(exception);

        // Assert
        Assert.Equal("System.InvalidOperationException: Delivery failed.", error);
    }

    [Fact]
    public void FormatFullSensitiveDetail_writes_the_whole_exception_with_its_stack_trace_and_inner_exceptions()
    {
        // Arrange
        var exception = Thrown(new InvalidOperationException("Delivery failed.", new HttpRequestException("https://storage.example/blob?sig=secret")));

        // Act
        var error = OutboxErrorFormatters.FormatFullSensitiveDetail(exception);

        // Assert
        Assert.Equal(exception.ToString(), error);
        Assert.Contains("sig=secret", error, StringComparison.Ordinal);
        Assert.Contains(nameof(Thrown), error, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatTypeAndMessage_is_the_default_error_formatter()
    {
        // Arrange
        var options = new OutboxOptions<DbContext>();

        // Act
        var formatter = options.ErrorFormatter;

        // Assert
        Assert.Equal<Func<Exception, string>>(OutboxErrorFormatters.FormatTypeAndMessage, formatter);
    }

    [Fact]
    public void Error_formatters_reject_a_null_exception()
    {
        // Arrange
        Exception exception = null!;

        // Act
        var typeAndMessage = Record.Exception(() => OutboxErrorFormatters.FormatTypeAndMessage(exception));
        var fullSensitiveDetail = Record.Exception(() => OutboxErrorFormatters.FormatFullSensitiveDetail(exception));

        // Assert
        Assert.IsType<ArgumentNullException>(typeAndMessage);
        Assert.IsType<ArgumentNullException>(fullSensitiveDetail);
    }

    /// <summary>
    /// Throws and catches an exception, so it carries a stack trace as a failed delivery would.
    /// </summary>
    /// <param name="exception">The exception to throw.</param>
    /// <returns>The caught exception.</returns>
    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception caught)
        {
            return caught;
        }
    }
}
