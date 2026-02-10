using System.Net;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace azure_devops.Tests;

public sealed class AzureDevOpsApiClientTests
{
    [Fact]
    public async Task GetJsonAsync_Maps401ToAuthFailed()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"message\":\"unauthorized\"}")
        });

        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<AzureDevOpsApiException>(() =>
            client.GetJsonAsync("_apis/projects", "req-auth"));

        Assert.Equal("auth_failed", ex.Code);
        Assert.Equal(401, ex.StatusCode);
        Assert.Equal("req-auth", ex.RequestId);
    }

    [Fact]
    public async Task GetJsonAsync_ParsesPayloadAndContinuationToken()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":[{\"id\":1}]}")
            };
            response.Headers.TryAddWithoutValidation("x-ms-continuationtoken", "token-1");
            return response;
        });

        var client = CreateClient(handler);
        var result = await client.GetJsonAsync("_apis/projects", "req-ok");

        Assert.Equal("req-ok", result.RequestId);
        Assert.Equal("token-1", result.ContinuationToken);
        Assert.NotNull(result.Data);
        var count = result.Data?["value"]?.AsArray().Count;
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task PatchJsonAsync_SendsPatchAndIdempotencyHeader()
    {
        HttpMethod? capturedMethod = null;
        string? capturedContentType = null;
        string? capturedIdempotencyKey = null;

        var handler = new StubHttpMessageHandler(request =>
        {
            capturedMethod = request.Method;
            capturedContentType = request.Content?.Headers.ContentType?.MediaType;
            capturedIdempotencyKey = request.Headers.TryGetValues("Idempotency-Key", out var values)
                ? values.FirstOrDefault()
                : null;

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":123}")
            };
        });

        var client = CreateClient(handler);
        var payload = new JsonArray
        {
            new JsonObject
            {
                ["op"] = "add",
                ["path"] = "/fields/System.Title",
                ["value"] = "test"
            }
        };

        var response = await client.PatchJsonAsync(
            requestUri: "_apis/wit/workitems/$Task?api-version=7.1",
            payload: payload,
            contentType: "application/json-patch+json",
            requestId: "req-patch",
            headers: new Dictionary<string, string>
            {
                ["Idempotency-Key"] = "idem-1"
            });

        Assert.True(response.Data is JsonNode);
        Assert.Equal(HttpMethod.Patch, capturedMethod);
        Assert.Equal("application/json-patch+json", capturedContentType);
        Assert.Equal("idem-1", capturedIdempotencyKey);
    }

    [Fact]
    public async Task PostJsonAsync_Maps409ToConflict()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent("{\"message\":\"repo exists\"}")
        });

        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<AzureDevOpsApiException>(() =>
            client.PostJsonAsync("_apis/git/repositories", new { name = "repo" }, "req-conflict"));

        Assert.Equal("conflict", ex.Code);
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("req-conflict", ex.RequestId);
    }

    private static AzureDevOpsApiClient CreateClient(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://example.com/")
        };

        var options = new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            RequestTimeoutSeconds = 5,
            MaxRetries = 0,
            RetryBaseDelayMs = 1,
            MaxFileContentBytes = 200_000
        };

        return new AzureDevOpsApiClient(httpClient, options, NullLogger<AzureDevOpsApiClient>.Instance);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(callback(request));
        }
    }
}
