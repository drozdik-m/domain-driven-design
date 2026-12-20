using MartinDrozdik.DDD.Testing.Attributes;
using Xunit;

namespace MartinDrozdik.DDD.Testing;

/// <summary>
/// Represents the result of an HTTP request with no response body.
/// </summary>
public readonly struct RequestResult
{
    private RequestResult(HttpResponseMessage response)
    {
        Response = response;
    }

    /// <summary>
    /// Gets the original HTTP response message.
    /// </summary>
    public readonly HttpResponseMessage Response { get; }

    /// <summary>
    /// Gets a value indicating whether the request succeeded.
    /// </summary>
    public bool IsSuccess => Response.IsSuccessStatusCode;

    /// <summary>
    /// Creates a <see cref="RequestResult"/> wrapping the provided HTTP response.
    /// </summary>
    /// <param name="responseMessage">The original HTTP response message.</param>
    /// <returns> A new instance of <see cref="RequestResult"/> representing a successful operation.</returns>
    public static RequestResult Create(HttpResponseMessage responseMessage) => new(responseMessage);

    /// <summary>
    /// Asserts that the request was successful. Fails the test with a helpful message if it wasn't.
    /// </summary>
    /// <returns><see cref="Task"/>.</returns>
    [AssertionMethod]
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
