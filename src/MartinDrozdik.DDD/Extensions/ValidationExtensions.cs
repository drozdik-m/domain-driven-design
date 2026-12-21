using System.Diagnostics.CodeAnalysis;
using FluentValidation;
using FluentValidation.Results;
using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;
using MartinDrozdik.DDD.Exceptions;

namespace MartinDrozdik.DDD.Extensions;

/// <summary>
/// Extensions for <see cref="ValidationResult"/> regarding <see cref="Error"/>s and exceptions.
/// </summary>
public static class ValidationExtensions
{
    /// <summary>
    /// Tries to get an error from the validation result.
    /// </summary>
    /// <param name="validationResult">The result to be parsed.</param>
    /// <param name="error">Output error if the validation failed.</param>
    /// <returns>True for invalid results, else false.</returns>
    public static bool TryGetError(this ValidationResult validationResult, [NotNullWhen(true)] out Error? error)
    {
        // No error
        if (validationResult.IsValid)
        {
            error = null;
            return false;
        }

        // Build the error
        error = validationResult.Errors.GetError();
        return true;
    }

    /// <summary>
    /// Converts a collection of <see cref="ValidationFailure"/> to an <see cref="Error"/> with the <see cref="ErrorCodes.InvalidObject"/> code.
    /// <para>
    /// Each failure becomes one detail.
    /// </para>
    /// </summary>
    /// <param name="failures">List of failures.</param>
    /// <returns>New <see cref="Error"/>.</returns>
    public static Error GetError(this IEnumerable<ValidationFailure> failures)
    {
        // Build the error
        var message = failures.Count() == 1
            ? WellKnownErrorMessages.InvariantError
            : WellKnownErrorMessages.InvariantErrors;

        var details = failures
            .Select(x => new ErrorDetail(x.PropertyName, x.ErrorMessage))
            .ToArray();

        return new ErrorBuilder()
            .WithMessage(message)
            .WithCode(ErrorCodes.InvalidObject)
            .WithDetails(details)
            .Build();
    }

    /// <summary>
    /// Converts a collection of <see cref="ValidationFailure"/> to a <see cref="BusinessRuleValidationException"/>.
    /// </summary>
    /// <param name="failures">List of failures.</param>
    /// <returns>New <see cref="Error"/>.</returns>
    public static BusinessRuleValidationException GetException(this IEnumerable<ValidationFailure> failures)
    {
        var error = failures.GetError();
        return error.ToValidationException();
    }

    /// <summary>
    /// Converts an <see cref="Error"/> to a <see cref="BusinessRuleException"/>.
    /// </summary>
    /// <param name="error">The <see cref="Error"/> to convert.</param>
    /// <returns>
    /// New <see cref="BusinessNotFoundException"/> for <see cref="ErrorCodes.NotFound"/>,
    /// <see cref="BusinessConflictException"/> for <see cref="ErrorCodes.Conflict"/>,
    /// otherwise <see cref="BusinessRuleException"/>.
    /// </returns>
    public static BusinessRuleException ToBusinessRuleException(this Error error)
    {
        if (error.Code == ErrorCodes.NotFound)
        {
            return new BusinessNotFoundException(error.Message, error.Exception)
            {
                Code = error.Code,
                Details = error.Details.Select(ToExceptionDetail),
            };
        }

        if (error.Code == ErrorCodes.Conflict)
        {
            return error.ToConflictException();
        }

        return new BusinessRuleException(error.Message, error.Exception)
        {
            Code = error.Code,
            Details = error.Details.Select(ToExceptionDetail),
        };
    }

    /// <summary>
    /// Converts an <see cref="Error"/> to a <see cref="BusinessRuleValidationException"/>.
    /// </summary>
    /// <param name="error">The <see cref="Error"/> to convert.</param>
    /// <returns>New <see cref="BusinessRuleValidationException"/>.</returns>
    public static BusinessRuleValidationException ToValidationException(this Error error)
    {
        return new BusinessRuleValidationException(error.Message, error.Exception)
        {
            Code = error.Code,
            Details = error.Details.Select(ToExceptionDetail),
        };
    }

    /// <summary>
    /// Converts an <see cref="Error"/> to a <see cref="BusinessConflictException"/>, whatever its code.
    /// </summary>
    /// <param name="error">The <see cref="Error"/> to convert.</param>
    /// <returns>New <see cref="BusinessConflictException"/>.</returns>
    public static BusinessConflictException ToConflictException(this Error error)
    {
        return new BusinessConflictException(error.Message, error.Exception)
        {
            Code = error.Code,
            Details = error.Details.Select(ToExceptionDetail),
        };
    }

    /// <summary>
    /// Tries to get an exception from the validation result.
    /// </summary>
    /// <param name="validationResult">The result to be parsed.</param>
    /// <param name="exception">Output exception if the validation failed.</param>
    /// <returns>True for invalid results, else false.</returns>
    public static bool TryGetException(this ValidationResult validationResult, [NotNullWhen(true)] out BusinessRuleValidationException? exception)
    {
        if (validationResult.TryGetError(out var error))
        {
            exception = error.ToValidationException();
            return true;
        }

        exception = null;
        return false;
    }

    /// <summary>
    /// Builds and returns a <see cref="BusinessRuleException"/>.
    /// </summary>
    /// <param name="errorBuilder">The source <see cref="ErrorBuilder"/>.</param>
    /// <returns>New <see cref="BusinessRuleException"/>.</returns>
    public static BusinessRuleException BuildBusinessException(this ErrorBuilder errorBuilder)
    {
        var error = errorBuilder.Build();
        return error.ToBusinessRuleException();
    }

    /// <summary>
    /// Builds and throws a <see cref="BusinessRuleValidationException"/>.
    /// </summary>
    /// <param name="errorBuilder">The source <see cref="ErrorBuilder"/>.</param>
    /// <returns>New <see cref="BusinessRuleValidationException"/>.</returns>
    public static BusinessRuleValidationException BuildValidationException(this ErrorBuilder errorBuilder)
    {
        var error = errorBuilder.Build();
        return error.ToValidationException();
    }

    /// <summary>
    /// Builds a <see cref="BusinessConflictException"/>, for a request that conflicts with the current state under a code of your own.
    /// </summary>
    /// <remarks>
    /// The web middleware answers it with 409 Conflict.
    /// With <see cref="ErrorCodes.Conflict"/> as the code, <see cref="BuildBusinessException(ErrorBuilder)"/> gives the same exception.
    /// </remarks>
    /// <param name="errorBuilder">The source <see cref="ErrorBuilder"/>.</param>
    /// <returns>New <see cref="BusinessConflictException"/>.</returns>
    public static BusinessConflictException BuildConflictException(this ErrorBuilder errorBuilder)
    {
        var error = errorBuilder.Build();
        return error.ToConflictException();
    }

    /// <summary>
    /// Performs validation and then throws a <see cref="BusinessRuleValidationException"/> if validation fails.
    /// </summary>
    /// <typeparam name="T">The type we are validating.</typeparam>
    /// <param name="validator">The validator this method is extending.</param>
    /// <param name="instance">The instance of the type we are validating.</param>
    public static void ValidateAndThrowBusiness<T>(this IValidator<T> validator, T instance)
    {
        var result = validator.Validate(instance);
        if (result.TryGetException(out var exception))
        {
            throw exception;
        }
    }

    /// <summary>
    /// Performs validation asynchronously and then throws a <see cref="BusinessRuleValidationException"/> if validation fails.
    /// </summary>
    /// <typeparam name="T">The type we are validating.</typeparam>
    /// <param name="validator">The validator this method is extending.</param>
    /// <param name="instance">The instance of the type we are validating.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task ValidateAndThrowBusinessAsync<T>(this IValidator<T> validator, T instance, CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(instance, cancellationToken);
        if (result.TryGetException(out var exception))
        {
            throw exception;
        }
    }

    /// <summary>
    /// Converts an <see cref="ErrorDetail"/> to an <see cref="ExceptionDetail"/>.
    /// </summary>
    /// <param name="errorDetail">The error to convert.</param>
    /// <returns>New converted <see cref="ExceptionDetail"/>.</returns>
    private static ExceptionDetail ToExceptionDetail(this ErrorDetail errorDetail)
    {
        return new ExceptionDetail(errorDetail.Key, errorDetail.Value);
    }
}
