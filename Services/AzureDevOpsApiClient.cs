using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using Microsoft.Extensions.Logging;

namespace azure_devops.Services;

public sealed class AzureDevOpsApiClient(
    HttpClient httpClient,
    AzureDevOpsOptions options,
    ILogger<AzureDevOpsApiClient> logger) : IAzureDevOpsApiClient
{
    public async Task<AzureDevOpsApiResponse<JsonNode?>> GetJsonAsync(
        string requestUri,
        string? requestId = null,
        CancellationToken cancellationToken = default)
    {
        requestId ??= Guid.NewGuid().ToString("N");
        return await SendJsonAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            requestId,
            cancellationToken);
    }

    public async Task<AzureDevOpsApiResponse<JsonNode?>> PostJsonAsync(
        string requestUri,
        object payload,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        requestId ??= Guid.NewGuid().ToString("N");
        return await SendJsonAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
                {
                    Content = BuildJsonContent(payload, contentType: "application/json")
                };

                AddHeaders(request, headers);
                return request;
            },
            requestId,
            cancellationToken);
    }

    public async Task<AzureDevOpsApiResponse<JsonNode?>> PatchJsonAsync(
        string requestUri,
        JsonNode payload,
        string contentType,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        requestId ??= Guid.NewGuid().ToString("N");
        return await SendJsonAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Patch, requestUri)
                {
                    Content = BuildJsonContent(payload, contentType)
                };

                AddHeaders(request, headers);
                return request;
            },
            requestId,
            cancellationToken);
    }

    public async Task<AzureDevOpsApiResponse<JsonNode?>> DeleteJsonAsync(
        string requestUri,
        string? requestId = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        requestId ??= Guid.NewGuid().ToString("N");
        return await SendJsonAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Delete, requestUri);
                AddHeaders(request, headers);
                return request;
            },
            requestId,
            cancellationToken);
    }

    private async Task<AzureDevOpsApiResponse<JsonNode?>> SendJsonAsync(
        Func<HttpRequestMessage> requestFactory,
        string requestId,
        CancellationToken cancellationToken)
    {
        var overallStopwatch = Stopwatch.StartNew();

        for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
        {
            using var request = requestFactory();
            request.Headers.TryAddWithoutValidation("X-Correlation-Id", requestId);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(options.RequestTimeoutSeconds));

            try
            {
                var attemptStopwatch = Stopwatch.StartNew();
                using var response = await httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token);

                if (ShouldRetry(response.StatusCode) && attempt < options.MaxRetries)
                {
                    var retryDelay = ComputeRetryDelay(response, attempt);
                    logger.LogWarning(
                        "Transient Azure DevOps response {StatusCode} for {RequestUri}. attempt={Attempt} requestId={RequestId} retryDelayMs={RetryDelayMs}",
                        (int)response.StatusCode,
                        request.RequestUri,
                        attempt + 1,
                        requestId,
                        (int)retryDelay.TotalMilliseconds);

                    await Task.Delay(retryDelay, cancellationToken);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw await BuildApiExceptionAsync(response, requestId, cancellationToken);
                }

                JsonNode? payload;
                var contentText = await response.Content.ReadAsStringAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(contentText))
                {
                    payload = null;
                }
                else
                {
                    payload = JsonNode.Parse(contentText);
                }

                var continuationToken = TryGetContinuationToken(response);

                attemptStopwatch.Stop();
                logger.LogInformation(
                    "Azure DevOps request succeeded. method={Method} uri={RequestUri} status={StatusCode} durationMs={DurationMs} requestId={RequestId}",
                    request.Method,
                    request.RequestUri,
                    (int)response.StatusCode,
                    attemptStopwatch.ElapsedMilliseconds,
                    requestId);

                return new AzureDevOpsApiResponse<JsonNode?>
                {
                    Data = payload,
                    RequestId = requestId,
                    ContinuationToken = continuationToken,
                    DurationMs = overallStopwatch.ElapsedMilliseconds
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < options.MaxRetries)
            {
                var retryDelay = ComputeRetryDelay(null, attempt);
                logger.LogWarning(
                    "Azure DevOps request timeout. attempt={Attempt} requestId={RequestId} retryDelayMs={RetryDelayMs}",
                    attempt + 1,
                    requestId,
                    (int)retryDelay.TotalMilliseconds);

                await Task.Delay(retryDelay, cancellationToken);
            }
            catch (HttpRequestException ex) when (attempt < options.MaxRetries)
            {
                var retryDelay = ComputeRetryDelay(null, attempt);
                logger.LogWarning(
                    ex,
                    "Azure DevOps network failure. attempt={Attempt} requestId={RequestId} retryDelayMs={RetryDelayMs}",
                    attempt + 1,
                    requestId,
                    (int)retryDelay.TotalMilliseconds);

                await Task.Delay(retryDelay, cancellationToken);
            }
            catch (AzureDevOpsApiException)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AzureDevOpsApiException(
                    code: "timeout",
                    message: "Azure DevOps request timed out.",
                    requestId: requestId,
                    innerException: ex);
            }
            catch (HttpRequestException ex)
            {
                throw new AzureDevOpsApiException(
                    code: "upstream_error",
                    message: "Unable to reach Azure DevOps.",
                    requestId: requestId,
                    innerException: ex);
            }
        }

        throw new AzureDevOpsApiException(
            code: "upstream_error",
            message: "Azure DevOps request failed after retries.",
            requestId: requestId);
    }

    private static HttpContent BuildJsonContent(object payload, string contentType)
    {
        var payloadString = payload switch
        {
            JsonNode node => node.ToJsonString(),
            _ => JsonSerializer.Serialize(payload)
        };

        return new StringContent(payloadString, Encoding.UTF8, contentType);
    }

    private static void AddHeaders(HttpRequestMessage request, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null)
        {
            return;
        }

        foreach (var (key, value) in headers)
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                request.Headers.TryAddWithoutValidation(key, value);
            }
        }
    }

    private static bool ShouldRetry(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;
    }

    private TimeSpan ComputeRetryDelay(HttpResponseMessage? response, int attempt)
    {
        var retryAfter = response?.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta;
        }

        if (retryAfter?.Date is { } date)
        {
            var until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
            {
                return until;
            }
        }

        var jitter = Random.Shared.Next(0, options.RetryBaseDelayMs);
        var multiplier = Math.Pow(2, attempt);
        var millis = (int)(options.RetryBaseDelayMs * multiplier) + jitter;
        return TimeSpan.FromMilliseconds(Math.Clamp(millis, options.RetryBaseDelayMs, 30_000));
    }

    private static string? TryGetContinuationToken(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("x-ms-continuationtoken", out var values))
        {
            return null;
        }

        return values.FirstOrDefault();
    }

    private static async Task<AzureDevOpsApiException> BuildApiExceptionAsync(
        HttpResponseMessage response,
        string requestId,
        CancellationToken cancellationToken)
    {
        string? responseBody = null;
        try
        {
            responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (responseBody.Length > 1_000)
            {
                responseBody = responseBody[..1_000];
            }
        }
        catch
        {
            // Swallow parsing failures while constructing a typed API exception.
        }

        var statusCode = (int)response.StatusCode;
        var retryAfterDelta = response.Headers.RetryAfter?.Delta;
        var retryAfter = retryAfterDelta.HasValue
            ? retryAfterDelta.Value.TotalSeconds.ToString("0")
            : response.Headers.RetryAfter?.Date?.ToString("O");

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new AzureDevOpsApiException(
                code: "auth_failed",
                message: "Azure DevOps authentication failed. Check PAT validity and scopes.",
                requestId: requestId,
                statusCode: statusCode,
                responseBody: responseBody),
            HttpStatusCode.NotFound => new AzureDevOpsApiException(
                code: "not_found",
                message: "Requested Azure DevOps resource was not found.",
                requestId: requestId,
                statusCode: statusCode,
                responseBody: responseBody),
            HttpStatusCode.Conflict => new AzureDevOpsApiException(
                code: "conflict",
                message: "Azure DevOps reported a resource conflict.",
                requestId: requestId,
                statusCode: statusCode,
                responseBody: responseBody),
            HttpStatusCode.TooManyRequests => new AzureDevOpsApiException(
                code: "rate_limited",
                message: "Azure DevOps rate limit reached.",
                requestId: requestId,
                statusCode: statusCode,
                retryAfter: retryAfter,
                responseBody: responseBody),
            _ when statusCode >= 500 => new AzureDevOpsApiException(
                code: "upstream_error",
                message: "Azure DevOps service returned an upstream error.",
                requestId: requestId,
                statusCode: statusCode,
                responseBody: responseBody),
            _ => new AzureDevOpsApiException(
                code: "request_failed",
                message: "Azure DevOps request failed.",
                requestId: requestId,
                statusCode: statusCode,
                responseBody: responseBody)
        };
    }
}
