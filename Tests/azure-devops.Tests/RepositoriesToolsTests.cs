using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Services;
using azure_devops.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace azure_devops.Tests;

public sealed class RepositoriesToolsTests
{
    [Fact]
    public async Task ListRepositoriesCore_ReturnsValidationError_WhenProjectMissing()
    {
        var apiClient = new FakeApiClient();

        var response = await RepositoriesTools.ListRepositoriesCore(
            apiClient,
            NullLogger.Instance,
            project: string.Empty,
            top: null);

        Assert.False(response.Ok);
        Assert.Equal("validation_error", response.Errors[0].Code);
    }

    [Fact]
    public async Task GetFileContentCore_TruncatesWhenLargerThanLimit()
    {
        var apiClient = new FakeApiClient
        {
            JsonResponse = new JsonObject
            {
                ["content"] = new string('A', 100)
            }
        };

        var options = new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            MaxFileContentBytes = 20
        };

        var response = await RepositoriesTools.GetFileContentCore(
            apiClient,
            NullLogger.Instance,
            options,
            "proj",
            "repo",
            "/README.md");

        Assert.True(response.Ok);
        Assert.True(response.Data?["truncated"]?.GetValue<bool>());
        Assert.Equal(20, response.Data?["maxBytes"]?.GetValue<int>());
    }

    private sealed class FakeApiClient : IAzureDevOpsApiClient
    {
        public JsonNode? JsonResponse { get; set; } = new JsonObject
        {
            ["value"] = new JsonArray()
        };

        public Task<AzureDevOpsApiResponse<JsonNode?>> GetJsonAsync(
            string requestUri,
            string? requestId = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
            {
                Data = JsonResponse?.DeepClone(),
                RequestId = requestId ?? "req-test",
                ContinuationToken = null,
                DurationMs = 1
            });
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PostJsonAsync(
            string requestUri,
            object payload,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
            {
                Data = JsonResponse?.DeepClone(),
                RequestId = requestId ?? "req-test",
                ContinuationToken = null,
                DurationMs = 1
            });
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PatchJsonAsync(
            string requestUri,
            JsonNode payload,
            string contentType,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
            {
                Data = JsonResponse?.DeepClone(),
                RequestId = requestId ?? "req-test",
                ContinuationToken = null,
                DurationMs = 1
            });
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> DeleteJsonAsync(
            string requestUri,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
            {
                Data = JsonResponse?.DeepClone(),
                RequestId = requestId ?? "req-test",
                ContinuationToken = null,
                DurationMs = 1
            });
        }
    }
}
