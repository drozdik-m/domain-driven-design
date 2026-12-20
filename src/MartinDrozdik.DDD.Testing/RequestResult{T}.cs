using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace MartinDrozdik.DDD.Testing;

/// <summary>
/// Represents the result of an HTTP request, bundling the parsed value (if successful)
/// and the original HTTP response for further inspection.
/// </summary>
/// <typeparam name="T">Type of the parsed model.</typeparam>
public readonly struct RequestResult<T>
{
    private readonly T? _value;

    private RequestResult(T? value, HttpResponseMessage response)
    {
        Response = response;
        _value = value;
    }

    /// <summary>
    /// Gets the original HTTP response message, regardless of whether the request succeeded.
    /// Useful for inspecting status codes, headers, and raw content.
    /// </summary>
    public readonly HttpResponseMessage Response { get; }

    /// <summary>
    /// Gets the parsed response value. Only valid when <see cref="IsSuccess"/> is <c>true</c>.
    /// </summary>
    public readonly T Value => _value is not null
        ? _value
        : throw new InvalidOperationException("Request was not successful.");

    /// <summary>
    /// Gets a value indicating whether the request succeeded and <see cref="Value"/> is available.
    /// </summary>
    [MemberNotNullWhen(true, nameof(Value))]
    public bool IsSuccess => _value is not null;

    /// <summary>
    /// Creates a successful <see cref="RequestResult{T}"/> with the provided value and HTTP response.
    /// </summary>
    /// <param name="value">The parsed model instance.</param>
    /// <param name="responseMessage">The original HTTP response message.</param>
    /// <returns> A new instance of <see cref="RequestResult{T}"/> representing a successful operation.</returns>
    public static RequestResult<T> Success(T value, HttpResponseMessage responseMessage) => new(value, responseMessage);

    /// <summary>
    /// Creates a failed <see cref="RequestResult{T}"/> with the provided HTTP response.
    /// </summary>
    /// <param name="responseMessage">The original HTTP response message.</param>
    /// <returns> A new instance of <see cref="RequestResult{T}"/> representing a failed operation.</returns>
    public static RequestResult<T> Failure(HttpResponseMessage responseMessage) => new(default, responseMessage);

    /// <summary>
    /// Asserts that the request was successful. Fails the test with a helpful message if it wasn't.
    /// </summary>
    /// <returns><see cref="Task"/>.</returns>
    public async Task EnsureSuccessAsync()
    {
        if (IsSuccess)
        {
            return;
        }

        var content = await Response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Fail($"Expected successful response but got {(int)Response.StatusCode} ({Response.ReasonPhrase}). Content: {content}");
    }
}
