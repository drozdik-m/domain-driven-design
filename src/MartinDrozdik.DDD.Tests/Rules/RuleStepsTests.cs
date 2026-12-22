using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Rules;
using MartinDrozdik.DDD.Testing;

namespace MartinDrozdik.DDD.Tests.Rules;

public class RuleStepsTests
{
    private const string Property = "Tags";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_and_WithProperty_reject_an_empty_property(string? property)
    {
        // Arrange
        var steps = new RuleSteps<string>(Property);

        // Act
        // Assert
        Assert.ThrowsAny<ArgumentException>(() => new RuleSteps<string>(property!));
        Assert.ThrowsAny<ArgumentException>(() => steps.WithProperty(property!));
    }

    [Fact]
    public void Methods_reject_null_arguments()
    {
        // Arrange
        var steps = new RuleSteps<string>(Property).AddCheck(_ => true, (_, _) => "Refused.");

        // Act
        // Assert
        Assert.Throws<ArgumentNullException>(() => steps.AddNormalization(null!));
        Assert.Throws<ArgumentNullException>(() => steps.AddCheck(null!, (_, _) => "Refused."));
        Assert.Throws<ArgumentNullException>(() => steps.WithCode(null!));
        Assert.Throws<ArgumentNullException>(() => steps.WithMessage(null!));
    }

    [Fact]
    public void Apply_without_steps_returns_the_same_value()
    {
        // Arrange
        var value = new List<string> { "a" };
        var steps = new RuleSteps<List<string>>(Property);

        // Act
        var result = steps.Apply(value);

        // Assert
        result.IsSuccess();
        Assert.Same(value, result.Value);
    }

    [Fact]
    public void Apply_runs_the_steps_in_order_and_passes_each_the_value_the_previous_one_left()
    {
        // Arrange
        var seen = new List<int>();
        var steps = new RuleSteps<int>(Property)
            .AddCheck(Record, (_, _) => "Refused.")
            .AddNormalization(value => value + 1)
            .AddCheck(Record, (_, _) => "Refused.")
            .AddNormalization(value => value * 10)
            .AddCheck(Record, (_, _) => "Refused.");

        // Act
        var result = steps.Apply(1);

        // Assert
        Assert.Equal(20, result.Value);
        Assert.Equal([1, 2, 20], seen);

        bool Record(int value)
        {
            seen.Add(value);
            return true;
        }
    }

    [Fact]
    public void Apply_runs_no_step_after_the_first_failed_check()
    {
        // Arrange
        var laterSteps = 0;
        var steps = new RuleSteps<int>(Property)
            .AddCheck(_ => false, (_, _) => "First.")
            .AddNormalization(value =>
            {
                laterSteps++;
                return value;
            })
            .AddCheck(
                _ =>
                {
                    laterSteps++;
                    return false;
                },
                (_, _) => "Second.");

        // Act
        var result = steps.Apply(1);

        // Assert
        Assert.Equal("First.", result.Error.Message);
        Assert.Equal(0, laterSteps);
    }

    [Fact]
    public void Apply_throws_when_a_normalization_returns_null()
    {
        // Arrange
        var steps = new RuleSteps<string>(Property).AddNormalization(_ => null!);

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => steps.Apply("text"));

        // Assert
        Assert.Contains(Property, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_check_reports_the_default_code_and_message()
    {
        // Arrange
        var steps = new RuleSteps<int>(Property)
            .AddNormalization(value => value + 1)
            .AddCheck(_ => false, (property, value) => $"{property} refused {value}.");

        // Act
        var result = steps.Apply(1);

        // Assert
        Assert.Equal(RuleSteps<int>.ToError(Property, ErrorCodes.InvalidObject, "Tags refused 2."), result.Error);
    }

    [Fact]
    public void WithCode_and_WithMessage_change_only_the_last_check_in_any_order()
    {
        // Arrange
        var steps = new RuleSteps<int>(Property)
            .AddCheck(value => value != 1, (_, _) => "Default.")
            .AddCheck(value => value != 2, (_, _) => "Default.")
            .WithMessage(value => $"Not {value}.")
            .WithCode("Custom");

        // Act
        var first = steps.Apply(1);
        var last = steps.Apply(2);

        // Assert
        Assert.Equal(RuleSteps<int>.ToError(Property, ErrorCodes.InvalidObject, "Default."), first.Error);
        Assert.Equal(RuleSteps<int>.ToError(Property, "Custom", "Not 2."), last.Error);
    }

    [Fact]
    public void WithCode_and_WithMessage_throw_without_a_check_right_before_them()
    {
        // Arrange
        var empty = new RuleSteps<int>(Property);
        var endsWithNormalization = empty.AddCheck(_ => true, (_, _) => "Refused.").AddNormalization(value => value);

        // Act
        // Assert
        foreach (var steps in new[] { empty, endsWithNormalization })
        {
            var code = Assert.Throws<InvalidOperationException>(() => steps.WithCode("Code"));
            var message = Assert.Throws<InvalidOperationException>(() => steps.WithMessage(_ => "Message"));
            Assert.StartsWith(nameof(RuleSteps<>.WithCode), code.Message, StringComparison.Ordinal);
            Assert.StartsWith(nameof(RuleSteps<>.WithMessage), message.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_method_leaves_the_original_steps_unchanged()
    {
        // Arrange
        var original = new RuleSteps<int>(Property).AddCheck(value => value > 0, (_, _) => "Default.");

        // Act
        _ = original.WithProperty("Other");
        _ = original.AddNormalization(_ => -1);
        _ = original.AddCheck(_ => false, (_, _) => "Refused.");
        _ = original.WithCode("Custom");
        _ = original.WithMessage(_ => "Custom.");

        // Assert
        Assert.Equal(1, original.Apply(1).Value);
        Assert.Equal(RuleSteps<int>.ToError(Property, ErrorCodes.InvalidObject, "Default."), original.Apply(0).Error);
    }

    [Fact]
    public void WithProperty_keeps_the_steps_and_changes_the_key_of_the_detail()
    {
        // Arrange
        var steps = new RuleSteps<int>(Property).AddCheck(_ => false, (property, _) => $"{property} refused.");

        // Act
        var result = steps.WithProperty("Other").Apply(1);

        // Assert
        Assert.Equal([new ErrorDetail("Other", "Other refused.")], result.Error.Details);
    }

    [Fact]
    public void ToError_uses_the_message_for_the_error_and_its_detail()
    {
        // Arrange
        var code = new ErrorCode("Custom");

        // Act
        var error = RuleSteps<int>.ToError(Property, code, "Refused.");

        // Assert
        Assert.Equal(code, error.Code);
        Assert.Equal("Refused.", error.Message);
        Assert.Equal([new ErrorDetail(Property, "Refused.")], error.Details);
    }
}
