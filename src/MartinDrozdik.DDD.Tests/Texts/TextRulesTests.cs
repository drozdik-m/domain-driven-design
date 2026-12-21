using System.Text.RegularExpressions;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Testing;
using MartinDrozdik.DDD.Texts;

namespace MartinDrozdik.DDD.Tests.Texts;

public class TextRulesTests
{
    private const string Property = "Description";

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void For_rejects_an_empty_property(string property)
    {
        // Arrange
        // Act
        // Assert
        Assert.Throws<ArgumentException>(() => TextRules.For(property));
    }

    [Fact]
    public void Apply_without_rules_returns_the_text_unchanged()
    {
        // Arrange
        var rules = TextRules.For(Property);

        // Act
        var result = rules.Apply("  Any text  ");

        // Assert
        result.IsSuccess();
        Assert.Equal("  Any text  ", result.Value);
    }

    [Fact]
    public void Apply_treats_null_as_an_empty_text()
    {
        // Arrange
        var rules = TextRules.For(Property);

        // Act
        var result = rules.Apply(null);

        // Assert
        result.IsSuccess();
        Assert.Equal(string.Empty, result.Value);
    }

    [Theory]
    [InlineData("  Anna  ", "Anna")]
    [InlineData("\tAnna\n", "Anna")]
    [InlineData("Anna", "Anna")]
    public void Trim_removes_leading_and_trailing_white_space(string value, string expected)
    {
        // Arrange
        var rules = TextRules.For(Property).Trim();

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void ToLowerInvariant_and_ToUpperInvariant_change_the_case()
    {
        // Arrange
        var lower = TextRules.For(Property).ToLowerInvariant();
        var upper = TextRules.For(Property).ToUpperInvariant();

        // Act
        var lowered = lower.Apply("Invoice-Scans");
        var uppered = upper.Apply("Invoice-Scans");

        // Assert
        Assert.Equal("invoice-scans", lowered.Value);
        Assert.Equal("INVOICE-SCANS", uppered.Value);
    }

    [Fact]
    public void Normalize_applies_a_custom_normalization()
    {
        // Arrange
        var rules = TextRules.For(Property).Normalize(value => value.Replace(' ', '-'));

        // Act
        var result = rules.Apply("invoice scans");

        // Assert
        Assert.Equal("invoice-scans", result.Value);
    }

    [Theory]
    [InlineData("abc", 3, "abc")]
    [InlineData("abcd", 3, "abc")]
    [InlineData("ab\U0001F600", 3, "ab")]
    [InlineData("cafe\u0301", 4, "caf")]
    public void Truncate_shortens_a_longer_text_without_cutting_a_character(string value, int maxLength, string expected)
    {
        // Arrange
        var rules = TextRules.For(Property).Truncate(maxLength);

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void Truncate_lets_a_later_MaxLength_pass()
    {
        // Arrange
        var rules = TextRules.For(Property).Trim().Truncate(5).MaxLength(5);

        // Act
        var result = rules.Apply("  A description far too long  ");

        // Assert
        Assert.Equal("A des", result.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Truncate_rejects_a_limit_that_is_not_positive(int limit)
    {
        // Arrange
        var rules = TextRules.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.Truncate(limit));
    }

    [Fact]
    public void Apply_throws_when_a_normalization_returns_null()
    {
        // Arrange
        var rules = TextRules.For(Property).Normalize(_ => null!);

        // Act
        // Assert
        Assert.Throws<InvalidOperationException>(() => rules.Apply("text"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NotEmpty_refuses_an_empty_text(string? value)
    {
        // Arrange
        var rules = TextRules.For(Property).NotEmpty();

        // Act
        var result = rules.Apply(value);

        // Assert
        result.IsFailure();
        Assert.Equal(ErrorCodes.InvalidObject, result.Error.Code);
        Assert.Equal("'Description' must not be empty.", result.Error.Message);
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("abcd", true)]
    [InlineData("ab", false)]
    public void MinLength_refuses_a_shorter_text(string value, bool isValid)
    {
        // Arrange
        var rules = TextRules.For(Property).MinLength(3);

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(isValid, result.IsSuccess);
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("ab", true)]
    [InlineData("abcd", false)]
    public void MaxLength_refuses_a_longer_text(string value, bool isValid)
    {
        // Arrange
        var rules = TextRules.For(Property).MaxLength(3);

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(isValid, result.IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Length_checks_reject_a_limit_that_is_not_positive(int limit)
    {
        // Arrange
        var rules = TextRules.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.MinLength(limit));
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.MaxLength(limit));
    }

    [Fact]
    public void Default_errors_name_the_property_and_the_limit()
    {
        // Arrange
        var rules = TextRules.For(Property).MaxLength(3);

        // Act
        var result = rules.Apply("abcd");

        // Assert
        var expected = "'Description' must be at most 3 characters long, but it is 4.";
        Assert.Equal(ErrorCodes.InvalidObject, result.Error.Code);
        Assert.Equal(expected, result.Error.Message);
        Assert.Equal([new ErrorDetail(Property, expected)], result.Error.Details);
    }

    [Fact]
    public void Steps_run_in_the_order_they_were_added()
    {
        // Arrange
        var trimFirst = TextRules.For(Property).Trim().MaxLength(3);
        var checkFirst = TextRules.For(Property).MaxLength(3).Trim();

        // Act
        var trimmedThenChecked = trimFirst.Apply(" abc ");
        var checkedThenTrimmed = checkFirst.Apply(" abc ");

        // Assert
        Assert.Equal("abc", trimmedThenChecked.Value);
        checkedThenTrimmed.IsFailure();
    }

    [Fact]
    public void The_first_failed_check_is_the_error()
    {
        // Arrange
        var rules = TextRules.For(Property)
            .NotEmpty().WithCode("Empty")
            .MaxLength(3).WithCode("TooLong");

        // Act
        var result = rules.Apply(string.Empty);

        // Assert
        Assert.Equal(new ErrorCode("Empty"), result.Error.Code);
        Assert.Single(result.Error.Details);
    }

    [Fact]
    public void WithCode_and_WithMessage_shape_the_error_of_the_check_before_them()
    {
        // Arrange
        const string message = "A project description may be at most 10 characters long.";
        var tooLong = new ErrorCode("ProjectDescriptionTooLong");
        var rules = TextRules.For(Property)
            .Trim()
            .NotEmpty()
            .MaxLength(10).WithCode(tooLong).WithMessage(message);

        // Act
        var result = rules.Apply("This description is too long.");

        // Assert
        var expected = new ErrorBuilder()
            .WithCode(tooLong)
            .WithMessage(message)
            .WithDetail(Property, message)
            .Build();
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void WithCode_leaves_the_other_checks_alone()
    {
        // Arrange
        var rules = TextRules.For(Property)
            .NotEmpty()
            .MaxLength(3).WithCode("TooLong");

        // Act
        var result = rules.Apply(null);

        // Assert
        Assert.Equal(ErrorCodes.InvalidObject, result.Error.Code);
        Assert.Equal("'Description' must not be empty.", result.Error.Message);
    }

    [Fact]
    public void WithMessage_builds_the_message_from_the_normalized_text()
    {
        // Arrange
        var rules = TextRules.For(Property)
            .Trim()
            .MaxLength(3).WithMessage(value => $"'{value}' is too long.");

        // Act
        var result = rules.Apply("  abcd  ");

        // Assert
        Assert.Equal("'abcd' is too long.", result.Error.Message);
    }

    [Fact]
    public void WithCode_and_WithMessage_require_a_check_right_before_them()
    {
        // Arrange
        var empty = TextRules.For(Property);
        var endsWithNormalization = TextRules.For(Property).NotEmpty().Trim();

        // Act
        // Assert
        Assert.Throws<InvalidOperationException>(() => empty.WithCode("Code"));
        Assert.Throws<InvalidOperationException>(() => empty.WithMessage("Message"));
        Assert.Throws<InvalidOperationException>(() => endsWithNormalization.WithCode("Code"));
        Assert.Throws<InvalidOperationException>(() => endsWithNormalization.WithMessage(_ => "Message"));
    }

    [Fact]
    public void Extending_shared_rules_leaves_them_unchanged()
    {
        // Arrange
        var shared = TextRules.For(Property).Trim().NotEmpty();

        // Act
        var extended = shared.MaxLength(3).WithCode("TooLong");

        // Assert
        Assert.True(shared.Apply("abcd").IsSuccess);
        Assert.True(extended.Apply("abcd").IsFailure);
    }

    [Fact]
    public void WithProperty_reports_the_same_rules_under_another_key()
    {
        // Arrange
        var street = TextRules.For("Street").NotEmpty();

        // Act
        var city = street.WithProperty("City");
        var result = city.Apply(string.Empty);

        // Assert
        Assert.Equal("Street", street.Property);
        Assert.Equal("City", city.Property);
        Assert.Equal("City", Assert.Single(result.Error.Details).Key);
    }

    [Fact]
    public void Format_refuses_a_text_in_another_format()
    {
        // Arrange
        var rules = TextRules.For(Property).Format(TextFormat.KebabCase);

        // Act
        var valid = rules.Apply("invoice-scans");
        var invalid = rules.Apply("InvoiceScans");

        // Assert
        valid.IsSuccess();
        Assert.Equal("'Description' must be written in kebab-case, such as 'invoice-scans'.", invalid.Error.Message);
    }

    [Fact]
    public void Matches_refuses_a_text_that_does_not_match()
    {
        // Arrange
        var rules = TextRules.For(Property).Matches(new Regex(@"^\d{4}/\d+\z", RegexOptions.None, TimeSpan.FromSeconds(1)));

        // Act
        var valid = rules.Apply("2024/15");
        var invalid = rules.Apply("2024-15");

        // Assert
        Assert.True(valid.IsSuccess);
        Assert.True(invalid.IsFailure);
    }

    [Fact]
    public void Must_refuses_a_text_the_predicate_rejects_with_its_message()
    {
        // Arrange
        var rules = TextRules.For(Property).Must(value => !value.Contains('@'), "A description may not contain '@'.");

        // Act
        var valid = rules.Apply("plain");
        var invalid = rules.Apply("a@b");

        // Assert
        valid.IsSuccess();
        Assert.Equal("A description may not contain '@'.", invalid.Error.Message);
    }

    [Fact]
    public void ApplyOrThrow_returns_the_normalized_text()
    {
        // Arrange
        var rules = TextRules.For(Property).Trim().NotEmpty();

        // Act
        var text = rules.ApplyOrThrow("  Anna  ");

        // Assert
        Assert.Equal("Anna", text);
    }

    [Fact]
    public void ApplyOrThrow_throws_a_validation_exception_carrying_the_error()
    {
        // Arrange
        var rules = TextRules.For(Property).MaxLength(3).WithCode("TooLong").WithMessage("Too long.");

        // Act
        var exception = Assert.Throws<BusinessRuleValidationException>(() => rules.ApplyOrThrow("abcd"));

        // Assert
        Assert.Equal(new ErrorCode("TooLong"), exception.Code);
        Assert.Equal("Too long.", exception.Message);
        Assert.Equal(["Too long."], exception.DetailsDictionary[Property]);
    }
}
