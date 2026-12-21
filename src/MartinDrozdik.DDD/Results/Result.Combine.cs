using MartinDrozdik.DDD.Errors;
using MartinDrozdik.DDD.Errors.WellKnown;

namespace MartinDrozdik.DDD.Results;

/// <content>
/// Combines several results carrying an <see cref="Error"/> into one, so a caller reports every failure at once.
/// </content>
/// <remarks>
/// <para>
/// When every result succeeds, the combined result holds their values as a tuple, in the order of the arguments.
/// When exactly one fails, the combined result carries that error unchanged, so its own code reaches the caller.
/// When several fail, it carries an <see cref="AggregateError"/> with the code <see cref="ErrorCodes.InvalidObject"/>:
/// its <see cref="Error.Details"/> join the details of every failure, and <see cref="AggregateError.Errors"/> keeps the failures with their codes.
/// </para>
/// </remarks>
public static partial class Result
{
    /// <summary>
    /// Combines two results into one that succeeds only when all of them do.
    /// </summary>
    /// <typeparam name="T1">Type of the value of the first result.</typeparam>
    /// <typeparam name="T2">Type of the value of the second result.</typeparam>
    /// <param name="first">The first result.</param>
    /// <param name="second">The second result.</param>
    /// <returns>The values as a tuple, the single error, or an <see cref="AggregateError"/> of all errors.</returns>
    public static Result<(T1 First, T2 Second), Error> Combine<T1, T2>(Result<T1, Error> first, Result<T2, Error> second)
    {
        if (Merge(ErrorOf(first), ErrorOf(second)) is { } error)
        {
            return error;
        }

        return (first.Value, second.Value);
    }

    /// <summary>
    /// Combines three results into one that succeeds only when all of them do.
    /// </summary>
    /// <typeparam name="T1">Type of the value of the first result.</typeparam>
    /// <typeparam name="T2">Type of the value of the second result.</typeparam>
    /// <typeparam name="T3">Type of the value of the third result.</typeparam>
    /// <param name="first">The first result.</param>
    /// <param name="second">The second result.</param>
    /// <param name="third">The third result.</param>
    /// <returns>The values as a tuple, the single error, or an <see cref="AggregateError"/> of all errors.</returns>
    public static Result<(T1 First, T2 Second, T3 Third), Error> Combine<T1, T2, T3>(Result<T1, Error> first, Result<T2, Error> second, Result<T3, Error> third)
    {
        if (Merge(ErrorOf(first), ErrorOf(second), ErrorOf(third)) is { } error)
        {
            return error;
        }

        return (first.Value, second.Value, third.Value);
    }

    /// <summary>
    /// Combines four results into one that succeeds only when all of them do.
    /// </summary>
    /// <typeparam name="T1">Type of the value of the first result.</typeparam>
    /// <typeparam name="T2">Type of the value of the second result.</typeparam>
    /// <typeparam name="T3">Type of the value of the third result.</typeparam>
    /// <typeparam name="T4">Type of the value of the fourth result.</typeparam>
    /// <param name="first">The first result.</param>
    /// <param name="second">The second result.</param>
    /// <param name="third">The third result.</param>
    /// <param name="fourth">The fourth result.</param>
    /// <returns>The values as a tuple, the single error, or an <see cref="AggregateError"/> of all errors.</returns>
    public static Result<(T1 First, T2 Second, T3 Third, T4 Fourth), Error> Combine<T1, T2, T3, T4>(Result<T1, Error> first, Result<T2, Error> second, Result<T3, Error> third, Result<T4, Error> fourth)
    {
        if (Merge(ErrorOf(first), ErrorOf(second), ErrorOf(third), ErrorOf(fourth)) is { } error)
        {
            return error;
        }

        return (first.Value, second.Value, third.Value, fourth.Value);
    }

    /// <summary>
    /// Combines five results into one that succeeds only when all of them do.
    /// </summary>
    /// <typeparam name="T1">Type of the value of the first result.</typeparam>
    /// <typeparam name="T2">Type of the value of the second result.</typeparam>
    /// <typeparam name="T3">Type of the value of the third result.</typeparam>
    /// <typeparam name="T4">Type of the value of the fourth result.</typeparam>
    /// <typeparam name="T5">Type of the value of the fifth result.</typeparam>
    /// <param name="first">The first result.</param>
    /// <param name="second">The second result.</param>
    /// <param name="third">The third result.</param>
    /// <param name="fourth">The fourth result.</param>
    /// <param name="fifth">The fifth result.</param>
    /// <returns>The values as a tuple, the single error, or an <see cref="AggregateError"/> of all errors.</returns>
    public static Result<(T1 First, T2 Second, T3 Third, T4 Fourth, T5 Fifth), Error> Combine<T1, T2, T3, T4, T5>(Result<T1, Error> first, Result<T2, Error> second, Result<T3, Error> third, Result<T4, Error> fourth, Result<T5, Error> fifth)
    {
        if (Merge(ErrorOf(first), ErrorOf(second), ErrorOf(third), ErrorOf(fourth), ErrorOf(fifth)) is { } error)
        {
            return error;
        }

        return (first.Value, second.Value, third.Value, fourth.Value, fifth.Value);
    }

    /// <summary>
    /// Combines six results into one that succeeds only when all of them do.
    /// </summary>
    /// <typeparam name="T1">Type of the value of the first result.</typeparam>
    /// <typeparam name="T2">Type of the value of the second result.</typeparam>
    /// <typeparam name="T3">Type of the value of the third result.</typeparam>
    /// <typeparam name="T4">Type of the value of the fourth result.</typeparam>
    /// <typeparam name="T5">Type of the value of the fifth result.</typeparam>
    /// <typeparam name="T6">Type of the value of the sixth result.</typeparam>
    /// <param name="first">The first result.</param>
    /// <param name="second">The second result.</param>
    /// <param name="third">The third result.</param>
    /// <param name="fourth">The fourth result.</param>
    /// <param name="fifth">The fifth result.</param>
    /// <param name="sixth">The sixth result.</param>
    /// <returns>The values as a tuple, the single error, or an <see cref="AggregateError"/> of all errors.</returns>
    public static Result<(T1 First, T2 Second, T3 Third, T4 Fourth, T5 Fifth, T6 Sixth), Error> Combine<T1, T2, T3, T4, T5, T6>(Result<T1, Error> first, Result<T2, Error> second, Result<T3, Error> third, Result<T4, Error> fourth, Result<T5, Error> fifth, Result<T6, Error> sixth)
    {
        if (Merge(ErrorOf(first), ErrorOf(second), ErrorOf(third), ErrorOf(fourth), ErrorOf(fifth), ErrorOf(sixth)) is { } error)
        {
            return error;
        }

        return (first.Value, second.Value, third.Value, fourth.Value, fifth.Value, sixth.Value);
    }

    /// <summary>
    /// Gets the error of a failed result.
    /// </summary>
    /// <typeparam name="T">Type of the value.</typeparam>
    /// <param name="result">The result.</param>
    /// <returns>The error, or null when the result succeeded.</returns>
    private static Error? ErrorOf<T>(Result<T, Error> result)
        => result.TryGetError(out var error) ? error : null;

    /// <summary>
    /// Merges the errors of failed results into one.
    /// </summary>
    /// <param name="errors">The error of each result, null for a success.</param>
    /// <returns>Null when nothing failed, the error itself when one did, else an <see cref="AggregateError"/>.</returns>
    private static Error? Merge(params ReadOnlySpan<Error?> errors)
    {
        Error? single = null;
        List<Error>? several = null;
        foreach (var error in errors)
        {
            if (error is null)
            {
                continue;
            }

            if (single is null)
            {
                single = error;
            }
            else
            {
                several ??= [single];
                several.Add(error);
            }
        }

        if (several is not null)
        {
            return new AggregateError(ErrorCodes.InvalidObject, WellKnownErrorMessages.InvariantErrors, several);
        }

        return single;
    }
}
