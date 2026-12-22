using System.Globalization;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Numbers;
using MartinDrozdik.DDD.Templates;
using MartinDrozdik.DDD.Testing;

namespace MartinDrozdik.DDD.Tests.Templates;

public class NumberValueObjectTests
{
    [Fact]
    public void Create_returns_an_instance_holding_the_normalized_number()
    {
        // Arrange
        // Act
        var result = Price.Create(9.995m);

        // Assert
        result.IsSuccess();
        Assert.Equal(10m, result.Value.Value);
    }

    [Theory]
    [InlineData(0, "PriceNotPositive")]
    [InlineData(1001, "InvalidObject")]
    public void Create_returns_the_error_of_the_first_failed_rule(int value, string code)
    {
        // Arrange
        // Act
        var result = Price.Create(value);

        // Assert
        result.IsFailure();
        Assert.Equal(new ErrorCode(code), result.Error.Code);
        Assert.Equal(nameof(Price), Assert.Single(result.Error.Details).Key);
    }

    [Fact]
    public void CreateOrThrow_returns_the_instance_or_throws_the_error()
    {
        // Arrange
        // Act
        var price = Price.CreateOrThrow(5);
        var exception = Assert.Throws<BusinessRuleValidationException>(() => Price.CreateOrThrow(0));

        // Assert
        Assert.Equal(5m, price.Value);
        Assert.Equal(new ErrorCode("PriceNotPositive"), exception.Code);
        Assert.Equal(["A price must be positive."], exception.DetailsDictionary[nameof(Price)]);
    }

    [Fact]
    public void The_constructor_refuses_a_default_checked_number()
    {
        // Arrange
        // Act
        // Assert
        // The default must not pass for a checked zero
        Assert.Null(default(CheckedNumber<Quantity, int>).Value);
        Assert.Throws<ArgumentException>(() => new Quantity(default));
    }

    [Fact]
    public void Equality_compares_the_number()
    {
        // Arrange
        var value1 = Price.CreateOrThrow(1.5m);
        var value2 = Price.CreateOrThrow(1.50m);
        var differentValue = Price.CreateOrThrow(2);

        // Act
        // Assert
        EqualityAssert.TestEqualityComparer(comparer: value1, value1, value2, differentValue);
        EqualityAssert.TestEqualityOperators<ValueObject>(value1, value2, differentValue);
    }

    [Fact]
    public void Instances_of_different_types_holding_the_same_number_are_not_equal()
    {
        // Arrange
        var quantity = Quantity.CreateOrThrow(5);
        var discount = Discount.CreateOrThrow(5);

        // Act
        // Assert
        Assert.False(quantity.Equals(discount));
        Assert.True(quantity != discount);
    }

    [Fact]
    public void Operators_order_instances_by_the_number()
    {
        // Arrange
        var low = Quantity.CreateOrThrow(9);
        var sameLow = Quantity.CreateOrThrow(9);
        var high = Quantity.CreateOrThrow(10);

        // Act
        // Assert
        Assert.True(low < high);
        Assert.False(high < low);
        Assert.False(low < sameLow);
        Assert.True(high > low);
        Assert.False(low > high);
        Assert.False(low > sameLow);
        Assert.True(low <= sameLow);
        Assert.False(high <= low);
        Assert.True(low >= sameLow);
        Assert.False(low >= high);
    }

    [Fact]
    public void A_null_is_lower_than_any_instance()
    {
        // Arrange
        Quantity? nothing = null;
        var zero = Quantity.CreateOrThrow(0);

        // Act
        // Assert
        Assert.True(nothing < zero);
        Assert.True(zero > nothing);
        Assert.False(nothing >= zero);
        Assert.True(nothing <= null);
        Assert.False(nothing < null);
        Assert.True(zero.CompareTo(nothing) > 0);
    }

    [Fact]
    public void Collections_sort_by_the_number()
    {
        // Arrange
        Quantity[] quantities = [Quantity.CreateOrThrow(10), Quantity.CreateOrThrow(9), Quantity.CreateOrThrow(1)];

        // Act
        var sorted = quantities.Order().Select(quantity => quantity.Value);

        // Assert
        Assert.Equal([1, 9, 10], sorted);
    }

    [Fact]
    public void Empty_holds_a_zero_the_rules_would_refuse()
    {
        // Arrange
        // Act
        var empty = Price.Empty;

        // Assert
        Assert.Equal(0m, empty.Value);
        Assert.Same(empty, Price.Empty);
        Assert.True(Price.Create(0).IsFailure);
    }

    [Fact]
    public void Empty_equals_a_valid_zero_but_not_the_empty_of_another_type()
    {
        // Arrange
        var zero = Quantity.CreateOrThrow(0);

        // Act
        // Assert
        Assert.Equal(Quantity.Empty, zero);
        Assert.NotEqual<ValueObject>(Quantity.Empty, Discount.Empty);
    }

    [Fact]
    public void ToString_does_not_depend_on_the_current_culture()
    {
        // Arrange
        var original = CultureInfo.CurrentCulture;
        var price = Price.CreateOrThrow(1.5m);

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");

            // Act
            var text = price.ToString();

            // Assert
            Assert.Equal("1.5", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // The private constructor form
    private sealed class Price : NumberValueObject<Price, decimal>, INumberValueObject<Price, decimal>
    {
        private Price(CheckedNumber<Price, decimal> number)
            : base(number)
        {
        }

        public static NumberRules<decimal> Rules { get; } = NumberRules<decimal>.For(nameof(Price))
            .Round(2, MidpointRounding.AwayFromZero)
            .Positive().WithCode("PriceNotPositive").WithMessage("A price must be positive.")
            .Max(1000);

        static Price INumberValueObject<Price, decimal>.New(CheckedNumber<Price, decimal> number) => new(number);
    }

    // The primary constructor form, public because nobody outside the library can make a checked number
    private sealed class Quantity(CheckedNumber<Quantity, int> number)
        : NumberValueObject<Quantity, int>(number), INumberValueObject<Quantity, int>
    {
        public static NumberRules<int> Rules { get; } = NumberRules<int>.For(nameof(Quantity)).NotNegative();

        static Quantity INumberValueObject<Quantity, int>.New(CheckedNumber<Quantity, int> number) => new(number);
    }

    private sealed class Discount(CheckedNumber<Discount, int> number)
        : NumberValueObject<Discount, int>(number), INumberValueObject<Discount, int>
    {
        public static NumberRules<int> Rules { get; } = NumberRules<int>.For(nameof(Discount)).Between(0, 100);

        static Discount INumberValueObject<Discount, int>.New(CheckedNumber<Discount, int> number) => new(number);
    }
}
