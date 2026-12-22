using System.Globalization;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Numbers;
using MartinDrozdik.DDD.Testing;

namespace MartinDrozdik.DDD.Tests.Numbers;

public class NumberRulesTests
{
    private const string Property = "Price";

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void For_and_WithProperty_reject_an_empty_property(string property)
    {
        // Arrange
        var rules = NumberRules<int>.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentException>(() => NumberRules<int>.For(property));
        Assert.Throws<ArgumentException>(() => rules.WithProperty(property));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void Apply_without_rules_returns_the_number_unchanged(int value)
    {
        // Arrange
        var rules = NumberRules<int>.For(Property);

        // Act
        var result = rules.Apply(value);

        // Assert
        result.IsSuccess();
        Assert.Equal(value, result.Value);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    public void Clamp_moves_a_number_outside_the_range_to_its_nearest_end(int value, int expected)
    {
        // Arrange
        var rules = NumberRules<int>.For(Property).Clamp(0, 10);

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void Normalize_applies_a_custom_normalization()
    {
        // Arrange
        var rules = NumberRules<int>.For(Property).Normalize(Math.Abs);

        // Act
        var result = rules.Apply(-5);

        // Assert
        Assert.Equal(5, result.Value);
    }

    [Theory]
    [InlineData(MidpointRounding.AwayFromZero, "0.13")]
    [InlineData(MidpointRounding.ToEven, "0.12")]
    public void Round_uses_the_given_mode(MidpointRounding mode, string expected)
    {
        // Arrange
        var rules = NumberRules<decimal>.For(Property).Round(2, mode);

        // Act
        var result = rules.Apply(0.125m);

        // Assert
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), result.Value);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("1.25", true)]
    [InlineData("1.2500", true)]
    [InlineData("-1.25", true)]
    [InlineData("1.251", false)]
    [InlineData("-1.251", false)]
    public void MaxDecimals_refuses_more_decimal_places_and_ignores_trailing_zeros(string value, bool isValid)
    {
        // Arrange
        var rules = NumberRules<decimal>.For(Property).MaxDecimals(2);

        // Act
        var result = rules.Apply(decimal.Parse(value, CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(isValid, result.IsSuccess);
    }

    [Fact]
    public void Decimal_places_the_type_cannot_round_to_fail_while_the_rules_are_built()
    {
        // Arrange
        var decimals = NumberRules<decimal>.For(Property);
        var doubles = NumberRules<double>.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => decimals.MaxDecimals(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => decimals.MaxDecimals(29));
        Assert.Throws<ArgumentOutOfRangeException>(() => doubles.MaxDecimals(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => decimals.Round(29, MidpointRounding.ToEven));
        Assert.Throws<ArgumentOutOfRangeException>(() => doubles.Round(-1, MidpointRounding.ToEven));
    }

    [Theory]
    [InlineData(nameof(NumberRules<>.Min), new[] { 3, 4 }, new[] { 2 })]
    [InlineData(nameof(NumberRules<>.Max), new[] { 2, 3 }, new[] { 4 })]
    [InlineData(nameof(NumberRules<>.Between), new[] { 3, 4, 5 }, new[] { 2, 6 })]
    [InlineData(nameof(NumberRules<>.GreaterThan), new[] { 4 }, new[] { 2, 3 })]
    [InlineData(nameof(NumberRules<>.LessThan), new[] { 2 }, new[] { 3, 4 })]
    [InlineData(nameof(NumberRules<>.Positive), new[] { 1 }, new[] { 0, -1 })]
    [InlineData(nameof(NumberRules<>.NotNegative), new[] { 0, 1 }, new[] { -1 })]
    [InlineData(nameof(NumberRules<>.NotZero), new[] { -1, 1 }, new[] { 0 })]
    [InlineData(nameof(NumberRules<>.Must), new[] { 2 }, new[] { 3 })]
    public void Checks_accept_and_refuse_the_numbers_around_their_limit(string check, int[] valid, int[] invalid)
    {
        // Arrange
        var rules = WithCheck(check);

        // Act
        var accepted = valid.Select(rules.Apply).ToList();
        var refused = invalid.Select(rules.Apply).ToList();

        // Assert
        Assert.All(accepted, result => Assert.True(result.IsSuccess));
        Assert.All(refused, result => Assert.True(result.IsFailure));
    }

    [Theory]
    [InlineData(nameof(NumberRules<>.Min), 2, "'Price' must be at least 3.")]
    [InlineData(nameof(NumberRules<>.Max), 4, "'Price' must be at most 3.")]
    [InlineData(nameof(NumberRules<>.Between), 6, "'Price' must be between 3 and 5.")]
    [InlineData(nameof(NumberRules<>.GreaterThan), 3, "'Price' must be greater than 3.")]
    [InlineData(nameof(NumberRules<>.LessThan), 3, "'Price' must be less than 3.")]
    [InlineData(nameof(NumberRules<>.Positive), 0, "'Price' must be greater than 0.")]
    [InlineData(nameof(NumberRules<>.NotNegative), -1, "'Price' must not be negative.")]
    [InlineData(nameof(NumberRules<>.NotZero), 0, "'Price' must not be zero.")]
    [InlineData(nameof(NumberRules<>.Must), 3, "Even only.")]
    public void Default_errors_name_the_property_and_the_limit(string check, int value, string expected)
    {
        // Arrange
        var rules = WithCheck(check);

        // Act
        var result = rules.Apply(value);

        // Assert
        Assert.Equal(ErrorCodes.InvalidObject, result.Error.Code);
        Assert.Equal(expected, result.Error.Message);
        Assert.Equal([new ErrorDetail(Property, expected)], result.Error.Details);
    }

    [Fact]
    public void Default_messages_do_not_depend_on_the_current_culture()
    {
        // Arrange
        var original = CultureInfo.CurrentCulture;
        var min = NumberRules<decimal>.For(Property).Min(1.5m);
        var decimals = NumberRules<decimal>.For(Property).MaxDecimals(2);

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");

            // Act
            var tooLow = min.Apply(1);
            var tooPrecise = decimals.Apply(0.001m);

            // Assert
            Assert.Equal("'Price' must be at least 1.5.", tooLow.Error.Message);
            Assert.Equal("'Price' must have at most 2 decimal places.", tooPrecise.Error.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Ranges_reject_a_minimum_above_the_maximum()
    {
        // Arrange
        var rules = NumberRules<int>.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.Between(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.Clamp(2, 1));
    }

    [Fact]
    public void Limits_reject_NaN()
    {
        // Arrange
        var rules = NumberRules<double>.For(Property);

        // Act
        // Assert
        Assert.Throws<ArgumentOutOfRangeException>("min", () => rules.Min(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>("max", () => rules.Max(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>("limit", () => rules.GreaterThan(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>("limit", () => rules.LessThan(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>("min", () => rules.Between(double.NaN, 1));
        Assert.Throws<ArgumentOutOfRangeException>("max", () => rules.Clamp(0, double.NaN));
    }

    [Fact]
    public void NaN_is_refused_whether_it_comes_in_or_a_normalization_makes_it()
    {
        // Arrange
        var empty = NumberRules<double>.For(Property);
        var clamped = empty.Clamp(0, 1);
        var dividing = empty.Normalize(value => value / value);

        // Act
        // Assert
        foreach (var result in new[] { empty.Apply(double.NaN), clamped.Apply(double.NaN), dividing.Apply(0) })
        {
            result.IsFailure();
            Assert.Equal(ErrorCodes.InvalidObject, result.Error.Code);
            Assert.Equal([new ErrorDetail(Property, "'Price' must be a number.")], result.Error.Details);
        }
    }

    [Fact]
    public void An_infinity_passes_until_a_limit_refuses_it()
    {
        // Arrange
        var empty = NumberRules<double>.For(Property);
        var limited = empty.Max(double.MaxValue);

        // Act
        var accepted = empty.Apply(double.PositiveInfinity);
        var refused = limited.Apply(double.PositiveInfinity);

        // Assert
        Assert.True(accepted.IsSuccess);
        Assert.True(refused.IsFailure);
    }

    [Fact]
    public void Steps_run_in_the_order_they_were_added()
    {
        // Arrange
        var clampFirst = NumberRules<int>.For(Property).Clamp(0, 10).Max(10);
        var checkFirst = NumberRules<int>.For(Property).Max(10).Clamp(0, 10);

        // Act
        var clamped = clampFirst.Apply(11);
        var refused = checkFirst.Apply(11);

        // Assert
        Assert.Equal(10, clamped.Value);
        refused.IsFailure();
    }

    [Fact]
    public void The_first_failed_check_is_the_error()
    {
        // Arrange
        var rules = NumberRules<int>.For(Property)
            .NotNegative().WithCode("Negative")
            .Min(10).WithCode("TooLow");

        // Act
        var negative = rules.Apply(-1);
        var tooLow = rules.Apply(1);

        // Assert
        Assert.Equal(new ErrorCode("Negative"), negative.Error.Code);
        Assert.Single(negative.Error.Details);
        Assert.Equal(new ErrorCode("TooLow"), tooLow.Error.Code);
    }

    [Fact]
    public void WithCode_and_WithMessage_shape_the_error_of_the_check_before_them()
    {
        // Arrange
        var rules = NumberRules<int>.For(Property)
            .Normalize(value => value * 2)
            .Max(10).WithCode("TooHigh").WithMessage(value => $"{value} is too high.");

        // Act
        var result = rules.Apply(6);

        // Assert
        var expected = new ErrorBuilder()
            .WithCode(new ErrorCode("TooHigh"))
            .WithMessage("12 is too high.")
            .WithDetail(Property, "12 is too high.")
            .Build();
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void WithCode_and_WithMessage_require_a_check_right_before_them()
    {
        // Arrange
        var empty = NumberRules<int>.For(Property);
        var endsWithNormalization = empty.Positive().Clamp(0, 10);

        // Act
        // Assert
        Assert.Throws<InvalidOperationException>(() => empty.WithCode("Code"));
        Assert.Throws<InvalidOperationException>(() => empty.WithMessage("Message"));
        Assert.Throws<InvalidOperationException>(() => endsWithNormalization.WithCode("Code"));
        Assert.Throws<InvalidOperationException>(() => endsWithNormalization.WithMessage(_ => "Message"));
    }

    [Fact]
    public void Extending_rules_leaves_the_original_unchanged()
    {
        // Arrange
        var original = NumberRules<int>.For(Property).NotNegative();

        // Act
        var extended = original.Max(10).WithProperty("Discount");

        // Assert
        Assert.Equal(Property, original.Property);
        original.Apply(11).IsSuccess();
        Assert.Equal("Discount", Assert.Single(extended.Apply(11).Error.Details).Key);
    }

    [Fact]
    public void ApplyOrThrow_returns_the_number_or_throws_the_error()
    {
        // Arrange
        var rules = NumberRules<int>.For(Property).Max(10).WithCode("TooHigh");

        // Act
        var value = rules.ApplyOrThrow(10);
        var exception = Assert.Throws<BusinessRuleValidationException>(() => rules.ApplyOrThrow(11));

        // Assert
        Assert.Equal(10, value);
        Assert.Equal(new ErrorCode("TooHigh"), exception.Code);
        Assert.Equal(["'Price' must be at most 10."], exception.DetailsDictionary[Property]);
    }

    private static NumberRules<int> WithCheck(string check)
    {
        var rules = NumberRules<int>.For(Property);
        return check switch
        {
            nameof(NumberRules<>.Min) => rules.Min(3),
            nameof(NumberRules<>.Max) => rules.Max(3),
            nameof(NumberRules<>.Between) => rules.Between(3, 5),
            nameof(NumberRules<>.GreaterThan) => rules.GreaterThan(3),
            nameof(NumberRules<>.LessThan) => rules.LessThan(3),
            nameof(NumberRules<>.Positive) => rules.Positive(),
            nameof(NumberRules<>.NotNegative) => rules.NotNegative(),
            nameof(NumberRules<>.NotZero) => rules.NotZero(),
            nameof(NumberRules<>.Must) => rules.Must(int.IsEvenInteger, "Even only."),
            _ => throw new ArgumentOutOfRangeException(nameof(check)),
        };
    }
}
