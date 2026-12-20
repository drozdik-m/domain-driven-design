using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;

namespace MartinDrozdik.DDD.Testing;

/// <summary>
/// Extensions for <see cref="TestedApp{TProgram}"/>.
/// Because manually wiring up HttpClient in every test is a special kind of suffering.
/// </summary>
public static class TestedAppExtensions
{
    private static CancellationToken CurrentToken => TestContext.Current.CancellationToken;

    /// <summary>
    /// Sends a GET request to the specified URI and attempts to parse the response body as JSON into the specified type <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">Type of the response model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult<T>> GetJsonAsync<T>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri)
    {
        var response = await testedApp.CreateClient().GetAsync(requestUri, CurrentToken);
        return await ProcessModelResponse<T>(testedApp, response, CurrentToken);
    }

    /// <summary>
    /// Sends a DELETE request to the specified URI and returns the result.
    /// </summary>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult> DeleteAsync(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri)
    {
        var response = await testedApp.CreateClient().DeleteAsync(requestUri, CurrentToken);
        return ProcessResponse(testedApp, response);
    }

    /// <summary>
    /// Sends a DELETE request to the specified URI and attempts to parse the response body as JSON into the specified type <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">Type of the response model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult<T>> DeleteJsonAsync<T>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri)
    {
        var response = await testedApp.CreateClient().DeleteAsync(requestUri, CurrentToken);
        return await ProcessModelResponse<T>(testedApp, response, CurrentToken);
    }

    /// <summary>
    /// Sends a POST request with a JSON body to the specified URI and returns the result.
    /// </summary>
    /// <typeparam name="T">Type of the request model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="payload">The JSON payload for the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult> PostJsonAsync<T>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri,
        T payload)
    {
        var content = JsonContent.Create(payload, options: JsonSerializerOptions.Web);
        var response = await testedApp.CreateClient().PostAsync(requestUri, content, CurrentToken);
        return ProcessResponse(testedApp, response);
    }

    /// <summary>
    /// Sends a POST request with a JSON body to the specified URI and attempts to parse the response body as JSON into the specified type <typeparamref name="TResponse"/>.
    /// </summary>
    /// <typeparam name="TRequest">Type of the request model.</typeparam>
    /// <typeparam name="TResponse">Type of the response model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="payload">The JSON payload for the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult<TResponse>> PostJsonWithResponseAsync<TRequest, TResponse>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri,
        TRequest payload)
    {
        var content = JsonContent.Create(payload, options: JsonSerializerOptions.Web);
        var response = await testedApp.CreateClient().PostAsync(requestUri, content, CurrentToken);
        return await ProcessModelResponse<TResponse>(testedApp, response, CurrentToken);
    }

    /// <summary>
    /// Sends a PUT request with a JSON body to the specified URI and returns the result.
    /// </summary>
    /// <typeparam name="T">Type of the request model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="payload">The JSON payload for the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult> PutJsonAsync<T>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri,
        T payload)
    {
        var content = JsonContent.Create(payload, options: JsonSerializerOptions.Web);
        var response = await testedApp.CreateClient().PutAsync(requestUri, content, CurrentToken);
        return ProcessResponse(testedApp, response);
    }

    /// <summary>
    /// Sends a PUT request with a JSON body to the specified URI and attempts to parse the response body as JSON into the specified type <typeparamref name="TResponse"/>.
    /// </summary>
    /// <typeparam name="TRequest">Type of the request model.</typeparam>
    /// <typeparam name="TResponse">Type of the response model.</typeparam>
    /// <param name="testedApp">The tested application.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="payload">The JSON payload for the request.</param>
    /// <returns>The result of the request.</returns>
    public static async Task<RequestResult<TResponse>> PutJsonWithResponseAsync<TRequest, TResponse>(
        this ITestedApp testedApp,
        [StringSyntax(StringSyntaxAttribute.Uri)] string? requestUri,
        TRequest payload)
    {
        var content = JsonContent.Create(payload, options: JsonSerializerOptions.Web);
        var response = await testedApp.CreateClient().PutAsync(requestUri, content, CurrentToken);
        return await ProcessModelResponse<TResponse>(testedApp, response, CurrentToken);
    }

    private static RequestResult ProcessResponse(ITestedApp testedApp, HttpResponseMessage response)
    {
        LogResponse(testedApp.TestOutputHelper, response);
        return RequestResult.Create(response);
    }

    private static async Task<RequestResult<T>> ProcessModelResponse<T>(
        ITestedApp testedApp,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
        LogResponse(testedApp.TestOutputHelper, response, responseContent);

        if (!response.IsSuccessStatusCode)
        {
            return RequestResult<T>.Failure(response);
        }

        var responseModel = JsonSerializer.Deserialize<T>(responseContent, JsonSerializerOptions.Web);
        if (responseModel is null)
        {
            Assert.Fail($"Failed to parse response content as JSON of type {typeof(T).FullName}. Content: {responseContent}");
        }

        return RequestResult<T>.Success(responseModel, response);
    }

    private static void LogResponse(
        ITestOutputHelper outputHelper,
        HttpResponseMessage response,
        string? responseContent = null)
    {
        var body = responseContent is not null
            ? Environment.NewLine + responseContent
            : string.Empty;

        outputHelper.WriteLine($"HTTP {(int)response.StatusCode} ({response.ReasonPhrase}){body}");
    }
}
