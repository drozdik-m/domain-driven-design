using System.Net.Mime;
using FluentValidation;
using MartinDrozdik.DDD.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MartinDrozdik.DDD.Testing.Errors;

/// <summary>
/// Provides registration of endpoints that return errors for testing error pipelines.
/// </summary>
public static class ErrorEndpoints
{
    /// <summary>
    /// The code of the <see cref="BusinessRuleException"/> the business-rule endpoint throws.
    /// </summary>
    public const string BusinessRuleCode = "QualityTestingBusinessRule";

    /// <summary>
    /// The code of the <see cref="BusinessRuleValidationException"/> the business-rule-validation endpoint throws.
    /// </summary>
    public const string BusinessRuleValidationCode = "QualityTestingBusinessRuleValidation";

    /// <summary>
    /// The code of the <see cref="BusinessConflictException"/> the conflict endpoint throws.
    /// </summary>
    public const string BusinessConflictCode = "QualityTestingBusinessConflict";

    /// <summary>
    /// Gets the base path of the error endpoints. Should be unique to avoid conflicts with actual app endpoints.
    /// </summary>
    public static string BasePath => "v1/quality-testing-error-path-that-wont-conflict";

    /// <summary>
    /// Registers endpoints that throw different types of exceptions to test error handling.
    /// </summary>
    /// <param name="app">The app to extend.</param>
    /// <returns>Error group.</returns>
    public static RouteGroupBuilder MapErrorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(BasePath).WithTags("Errors");

        group.MapGet("exception", GetException)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("not-found-exception", GetBusinessNotFound)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("conflict-exception", GetBusinessConflict)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError);

        group.MapGet("concurrency-exception", GetConcurrencyException)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError);

        group.MapGet("business-rule-exception", GetBusinessRuleException)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("business-rule-validation-exception", GetBusinessRuleValidationException)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("validation-exception", GetValidationException)
            .Produces<string>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError)
            .Produces<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest);

        return group;
    }

    private static async Task<string> GetException()
    {
        throw new Exception("This is a general exception");
    }

    private static async Task<string> GetBusinessNotFound()
    {
        throw new BusinessNotFoundException("Could not find this mate.")
        {
            Details =
            [
                new ExceptionDetail("Error1", "This is error message 1"),
                new ExceptionDetail("Error2", "This is error message 2"),
            ],
        };
    }

    private static string GetBusinessConflict()
    {
        throw new BusinessConflictException("Someone else got here first.")
        {
            Code = BusinessConflictCode,
            Details =
            [
                new ExceptionDetail("Error1", "This is error message 1"),
            ],
        };
    }

    private static string GetConcurrencyException()
    {
        throw new DbUpdateConcurrencyException("The database operation was expected to affect 1 row(s), but actually affected 0 row(s).");
    }

    private static string GetBusinessRuleException()
    {
        throw new BusinessRuleException("This is a general exception")
        {
            Code = BusinessRuleCode,
            Details =
            [
                new ExceptionDetail("Error1", "This is error message 1"),
                new ExceptionDetail("Error2", "This is error message 2"),
            ],
        };
    }

    private static string GetBusinessRuleValidationException()
    {
        throw new BusinessRuleValidationException("This is a general exception")
        {
            Code = BusinessRuleValidationCode,
            Details =
            [
                new ExceptionDetail("Error1", "This is error message 1"),
                new ExceptionDetail("Error2", "This is error message 2"),
            ],
        };
    }

    private static IResult GetValidationException()
    {
        var validator = new ErrorValidator();
        var errorClass = new ErrorClass();
        validator.ValidateAndThrow(errorClass);
        return TypedResults.Ok();
    }

    /// <summary>
    /// Used to demonstrate validation errors.
    /// </summary>
    public class ErrorClass
    {
        /// <summary>
        /// Gets or sets an arbitrary string value.
        /// </summary>
        public string String1 { get; set; } = string.Empty;

        /// <inheritdoc cref="String1" />
        public string String2 { get; set; } = string.Empty;
    }

    private class ErrorValidator : AbstractValidator<ErrorClass>
    {
        public ErrorValidator()
        {
            RuleFor(e => e.String1).NotEmpty().WithMessage("This is error message 1");
            RuleFor(e => e.String2).NotEmpty().WithMessage("This is error message 2");
        }
    }
}
