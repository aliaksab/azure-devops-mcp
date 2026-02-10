using System.Diagnostics;
using System.Text.Json.Nodes;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;

namespace azure_devops.Tools;

internal static class ToolExecution
{
    public const int DefaultTop = 50;
    public const int MaxTop = 200;

    public static int NormalizeTop(int? top)
    {
        var requested = top ?? DefaultTop;
        return Math.Clamp(requested, 1, MaxTop);
    }

    public static async Task<ToolResponse<JsonNode?>> RunAsync(
        string operation,
        string requestId,
        ILogger logger,
        Func<Task<ToolResponse<JsonNode?>>> action)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var response = await action();
            response.Meta.DurationMs = stopwatch.ElapsedMilliseconds;

            logger.LogInformation(
                "Tool {Operation} completed. ok={Ok} durationMs={DurationMs} requestId={RequestId}",
                operation,
                response.Ok,
                response.Meta.DurationMs,
                requestId);

            return response;
        }
        catch (AzureDevOpsApiException ex)
        {
            logger.LogWarning(
                ex,
                "Tool {Operation} failed with Azure DevOps error. code={Code} requestId={RequestId}",
                operation,
                ex.Code,
                ex.RequestId);

            var response = ToolResponses.FromApiException(ex);
            response.Meta.DurationMs = stopwatch.ElapsedMilliseconds;
            return response;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Tool {Operation} failed unexpectedly. requestId={RequestId}",
                operation,
                requestId);

            var response = ToolResponses.Error(
                code: "internal_error",
                message: "Unexpected internal error.",
                requestId: requestId,
                details: new { exception = ex.GetType().Name });

            response.Meta.DurationMs = stopwatch.ElapsedMilliseconds;
            return response;
        }
    }
}
