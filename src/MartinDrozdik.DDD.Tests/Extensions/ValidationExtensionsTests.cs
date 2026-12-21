using FluentValidation;
using FluentValidation.Results;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;
using MartinDrozdik.DDD.Extensions;

namespace MartinDrozdik.DDD.Tests.Extensions;

public class ValidationExtensionsTests
{
    [Fact]
    public void TryGetError_should_return_false_for_valid_result()
    {
        var result = new ValidationResult();

        var hasError = result.TryGetError(out var error);

        Assert.False(hasError);
        Assert.Null(error);
    }

    [Fact]
    public void TryGetError_should_return_true_and_error_for_invalid_result()
    {
        var result = new ValidationResult(new[]
        {
            new ValidationFailure("Name", "is required")
            {
                ErrorCode = "REQUIRED",
                AttemptedValue = null,
            },
        });

        var hasError = result.TryGetError(out var error);

        Assert.True(hasError);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.InvalidObject, error.Code);
        Assert.Equal([new ErrorDetail("Name", "is required")], error.Details);
    }

    [Fact]
    public void GetError_should_create_error_with_single_invariant_message()
    {
        var failures = new[]
        {
            new ValidationFailure("Name", "is required")
            {
                ErrorCode = "REQUIRED",
                AttemptedValue = null,
            },
        };

        var error = failures.GetError();

        Assert.Equal(ErrorCodes.InvalidObject, error.Code);
        Assert.Equal(WellKnownErrorMessages.InvariantError, error.Message);
        Assert.Equal([new ErrorDetail("Name", "is required")], error.Details);
    }

    [Fact]
    public void GetError_maps_the_property_name_to_the_message_and_leaves_out_the_code_and_the_attempted_value()
    {
        var failures = new[]
        {
            new ValidationFailure("Email", "is not an e-mail address")
            {
                ErrorCode = "EMAIL",
                AttemptedValue = "someone@example",
            },
        };

        var error = failures.GetError();

        Assert.Equal([new ErrorDetail("Email", "is not an e-mail address")], error.Details);
    }

    [Fact]
    public void GetError_should_create_error_with_plural_invariant_message()
    {
        var failures = new[]
        {
            new ValidationFailure("Name", "is required") { ErrorCode = "REQUIRED" },
            new ValidationFailure("Age", "must be greater than 0") { ErrorCode = "INVALID" },
        };

        var error = failures.GetError();

        Assert.Equal(ErrorCodes.InvalidObject, error.Code);
        Assert.Equal(WellKnownErrorMessages.InvariantErrors, error.Message);
        Assert.Equal(
            [
                new ErrorDetail("Name", "is required"),
                new ErrorDetail("Age", "must be greater than 0"),
            ],
            error.Details);
    }

    [Fact]
    public void GetException_should_return_business_rule_validation_exception()
    {
        var failures = new[]
        {
            new ValidationFailure("Name", "is required") { ErrorCode = "REQUIRED" },
        };

        var exception = failures.GetException();

        Assert.IsType<BusinessRuleValidationException>(exception);
        Assert.Equal(WellKnownErrorMessages.InvariantError, exception.Message);
        Assert.Equal(ErrorCodes.InvalidObject, exception.Code);
        Assert.Equal(new Dictionary<string, string[]> { ["Name"] = ["is required"] }, exception.DetailsDictionary);
    }

    [Fact]
    public void ToBusinessRuleException_should_convert_error_correctly()
    {
        var error = new ErrorBuilder()
            .WithCode(ErrorCodes.InvalidObject)
            .WithMessage("Failure")
            .WithDetail("field", "invalid")
            .Build();

        var exception = error.ToBusinessRuleException();

        Assert.IsType<BusinessRuleException>(exception);
        Assert.Equal("Failure", exception.Message);
        Assert.Equal(ErrorCodes.InvalidObject, exception.Code);
        Assert.Single(exception.Details);
        Assert.Contains(exception.Details, e => e.Key == "field" && e.Value == "invalid");
    }

    [Fact]
    public void ToBusinessRuleException_should_convert_not_found_error_correctly()
    {
        var error = new ErrorBuilder()
            .WithCode(ErrorCodes.NotFound)
            .WithMessage("Failure")
            .WithDetail("field", "invalid")
            .Build();

        var exception = error.ToBusinessRuleException();

        Assert.IsType<BusinessNotFoundException>(exception);
        Assert.Equal("Failure", exception.Message);
        Assert.Equal(ErrorCodes.NotFound, exception.Code);
        Assert.Single(exception.Details);
        Assert.Contains(exception.Details, e => e.Key == "field" && e.Value == "invalid");
    }

    [Fact]
    public void ToBusinessRuleException_converts_a_conflict_error_to_a_conflict_exception()
    {
        // Arrange
        var error = new ErrorBuilder()
            .WithCode(ErrorCodes.Conflict)
            .WithMessage("Failure")
            .WithDetail("field", "stale")
            .Build();

        // Act
        var exception = error.ToBusinessRuleException();

        // Assert
        Assert.IsType<BusinessConflictException>(exception);
        Assert.Equal("Failure", exception.Message);
        Assert.Equal(ErrorCodes.Conflict, exception.Code);
        Assert.Contains(exception.Details, e => e.Key == "field" && e.Value == "stale");
    }

    [Fact]
    public void TryGetException_should_return_false_for_valid_result()
    {
        var result = new ValidationResult();

        var hasException = result.TryGetException(out var exception);

        Assert.False(hasException);
        Assert.Null(exception);
    }

    [Fact]
    public void TryGetException_should_return_true_and_exception_for_invalid_result()
    {
        var result = new ValidationResult(new[]
        {
           new ValidationFailure("Name", "is required") { ErrorCode = "REQUIRED" },
        });

        var hasException = result.TryGetException(out var exception);

        Assert.True(hasException);
        Assert.IsType<BusinessRuleValidationException>(exception);
        Assert.Equal(WellKnownErrorMessages.InvariantError, exception.Message);
        Assert.Equal(ErrorCodes.InvalidObject, exception.Code);
        Assert.Equal(["is required"], exception.DetailsDictionary["Name"]);
    }

    [Fact]
    public void BuildBusinessException_should_build_and_convert_error()
    {
        var exception = new ErrorBuilder()
            .WithCode(ErrorCodes.InvalidObject)
            .WithMessage("Failure")
            .BuildBusinessException();

        Assert.IsType<BusinessRuleException>(exception);
        Assert.Equal("Failure", exception.Message);
    }

    [Fact]
    public void BuildValidationException_should_build_and_convert_error()
    {
        var exception = new ErrorBuilder()
            .WithCode(ErrorCodes.InvalidObject)
            .WithMessage("Failure")
            .BuildValidationException();

        Assert.IsType<BusinessRuleValidationException>(exception);
        Assert.Equal("Failure", exception.Message);
        Assert.Equal(ErrorCodes.InvalidObject, exception.Code);
    }

    [Fact]
    public void BuildConflictException_keeps_its_own_code_details_and_cause()
    {
        // Arrange
        var cause = new InvalidOperationException("Saved in between.");

        // Act
        var exception = new ErrorBuilder()
            .WithCode("InvoiceChanged")
            .WithMessage("Someone changed the invoice.")
            .WithDetail("Version", "stale")
            .WithCause(cause)
            .BuildConflictException();

        // Assert
        Assert.IsType<BusinessConflictException>(exception);
        Assert.Equal("Someone changed the invoice.", exception.Message);
        Assert.Equal(new ErrorCode("InvoiceChanged"), exception.Code);
        Assert.Equal(["stale"], exception.DetailsDictionary["Version"]);
        Assert.Same(cause, exception.InnerException);
    }

    [Fact]
    public void ToConflictException_converts_any_code_to_a_conflict_exception()
    {
        // Arrange
        var error = new ErrorBuilder()
            .WithCode(ErrorCodes.InvalidObject)
            .WithMessage("Failure")
            .Build();

        // Act
        var exception = error.ToConflictException();

        // Assert
        Assert.IsType<BusinessConflictException>(exception);
        Assert.Equal(ErrorCodes.InvalidObject, exception.Code);
    }

    [Fact]
    public void ValidateAndThrowBusiness_should_throw_for_invalid_instance()
    {
        var validator = new TestValidator();
        Assert.Throws<BusinessRuleValidationException>(() =>
            validator.ValidateAndThrowBusiness(new TestModel()));
    }

    [Fact]
    public Task ValidateAndThrowBusinessAsync_should_throw_for_invalid_instance()
    {
        var validator = new TestValidator();
        return Assert.ThrowsAsync<BusinessRuleValidationException>(async () =>
            await validator.ValidateAndThrowBusinessAsync(new TestModel(), CancellationToken.None));
    }

    private sealed class TestModel
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class TestValidator : AbstractValidator<TestModel>
    {
        public TestValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty()
                .WithErrorCode("REQUIRED");
        }
    }
}
