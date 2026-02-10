using System.Text.Json.Nodes;

namespace azure_devops.Services;

public interface IAzureDevOpsApiClient
{
    Task<AzureDevOpsApiResponse<JsonNode?>> GetJsonAsync(
        string requestUri,
        string? requestId = null,
        CancellationToken cancellationToken = default);

    Task<AzureDevOpsApiResponse<JsonNode?>> PostJsonAsync(
        string requestUri,
        object payload,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);

    Task<AzureDevOpsApiResponse<JsonNode?>> PatchJsonAsync(
        string requestUri,
        JsonNode payload,
        string contentType,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);

    Task<AzureDevOpsApiResponse<JsonNode?>> DeleteJsonAsync(
        string requestUri,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);
}
