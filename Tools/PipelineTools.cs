using System.ComponentModel;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace azure_devops.Tools;

[McpServerToolType]
public static class PipelineTools
{
    [McpServerTool, Description("Queue a pipeline run.")]
    public static Task<ToolResponse<JsonNode?>> QueuePipelineRun(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Pipeline ID.")] int pipelineId,
        [Description("Branch ref to run (prefer refs/heads/main).")] string branchRef,
        [Description("Optional variables to pass into the run.")] Dictionary<string, string>? variables = null,
        [Description("Optional template parameters for YAML pipeline.")]
        Dictionary<string, JsonNode?>? templateParameters = null,
        [Description("Must be true to execute write operation.")] bool confirm = false,
        [Description("Optional idempotency key echoed in logs and response metadata.")] string? idempotencyKey = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (pipelineId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Pipeline ID must be greater than zero.", requestId));
        }

        if (string.IsNullOrWhiteSpace(branchRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("branchRef must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PipelineTools));
        return ToolExecution.RunAsync(nameof(QueuePipelineRun), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(QueuePipelineRun),
                requestId: requestId,
                project: project,
                confirm: confirm,
                idempotencyKey: idempotencyKey,
                writeSafetyGate: writeSafetyGate,
                logger: logger);
            if (denied is not null)
            {
                return denied;
            }

            var payload = new JsonObject
            {
                ["resources"] = new JsonObject
                {
                    ["repositories"] = new JsonObject
                    {
                        ["self"] = new JsonObject
                        {
                            ["refName"] = branchRef
                        }
                    }
                }
            };

            if (variables is not null && variables.Count > 0)
            {
                var variablesNode = new JsonObject();
                foreach (var (key, value) in variables)
                {
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        continue;
                    }

                    variablesNode[key] = new JsonObject
                    {
                        ["value"] = value
                    };
                }

                if (variablesNode.Count > 0)
                {
                    payload["variables"] = variablesNode;
                }
            }

            if (templateParameters is not null && templateParameters.Count > 0)
            {
                var parametersNode = new JsonObject();
                foreach (var (key, value) in templateParameters)
                {
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        continue;
                    }

                    parametersNode[key] = value?.DeepClone();
                }

                if (parametersNode.Count > 0)
                {
                    payload["templateParameters"] = parametersNode;
                }
            }

            var projectEscaped = Uri.EscapeDataString(project);
            var url =
                $"{projectEscaped}/_apis/pipelines/{pipelineId}/runs?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.PostJsonAsync(
                requestUri: url,
                payload: payload,
                requestId: requestId,
                headers: WriteToolPolicy.BuildHeaders(idempotencyKey));

            var data = new JsonObject
            {
                ["project"] = project,
                ["pipelineId"] = pipelineId,
                ["branchRef"] = branchRef,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["run"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Queued pipeline run for pipeline '{pipelineId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("List pipelines for a project.")]
    public static Task<ToolResponse<JsonNode?>> ListPipelines(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Optional pipeline folder path.")] string? folder = null,
        [Description("Maximum results, default 50 and max 200.")] int? top = null,
        [Description("Optional continuation token.")] string? continuationToken = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PipelineTools));
        return ToolExecution.RunAsync(nameof(ListPipelines), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var queryParts = new List<string>
            {
                $"$top={normalizedTop}",
                $"api-version={AzureDevOpsOptions.ApiVersion}"
            };

            if (!string.IsNullOrWhiteSpace(folder))
            {
                queryParts.Add($"folder={Uri.EscapeDataString(folder)}");
            }

            if (!string.IsNullOrWhiteSpace(continuationToken))
            {
                queryParts.Add($"continuationToken={Uri.EscapeDataString(continuationToken)}");
            }

            var url = $"{projectEscaped}/_apis/pipelines?{string.Join("&", queryParts)}";
            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var pipelines = apiResponse.Data?["value"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["project"] = project,
                ["folder"] = folder,
                ["pipelines"] = pipelines,
                ["count"] = pipelines.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {pipelines.Count} pipeline(s).",
                data: data,
                requestId: apiResponse.RequestId,
                paging: new PagingMeta
                {
                    Top = normalizedTop,
                    ContinuationToken = apiResponse.ContinuationToken,
                    HasMore = !string.IsNullOrWhiteSpace(apiResponse.ContinuationToken)
                });
        });
    }

    [McpServerTool, Description("List runs for a pipeline.")]
    public static Task<ToolResponse<JsonNode?>> ListPipelineRuns(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Pipeline ID.")] int pipelineId,
        [Description("Optional branch name filter.")] string? branch = null,
        [Description("Optional result filter (e.g. succeeded, failed).")]
        string? resultFilter = null,
        [Description("Maximum results, default 50 and max 200.")] int? top = null,
        [Description("Optional continuation token.")] string? continuationToken = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (pipelineId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Pipeline ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PipelineTools));
        return ToolExecution.RunAsync(nameof(ListPipelineRuns), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var queryParts = new List<string>
            {
                $"$top={normalizedTop}",
                $"api-version={AzureDevOpsOptions.ApiVersion}"
            };

            if (!string.IsNullOrWhiteSpace(branch))
            {
                queryParts.Add($"branch={Uri.EscapeDataString(branch)}");
            }

            if (!string.IsNullOrWhiteSpace(resultFilter))
            {
                queryParts.Add($"result={Uri.EscapeDataString(resultFilter)}");
            }

            if (!string.IsNullOrWhiteSpace(continuationToken))
            {
                queryParts.Add($"continuationToken={Uri.EscapeDataString(continuationToken)}");
            }

            var url =
                $"{projectEscaped}/_apis/pipelines/{pipelineId}/runs?{string.Join("&", queryParts)}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var runs = apiResponse.Data?["value"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["project"] = project,
                ["pipelineId"] = pipelineId,
                ["branch"] = branch,
                ["resultFilter"] = resultFilter,
                ["runs"] = runs,
                ["count"] = runs.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {runs.Count} run(s) for pipeline '{pipelineId}'.",
                data: data,
                requestId: apiResponse.RequestId,
                paging: new PagingMeta
                {
                    Top = normalizedTop,
                    ContinuationToken = apiResponse.ContinuationToken,
                    HasMore = !string.IsNullOrWhiteSpace(apiResponse.ContinuationToken)
                });
        });
    }

    [McpServerTool, Description("Get details for a pipeline run by run ID.")]
    public static Task<ToolResponse<JsonNode?>> GetPipelineRun(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Pipeline run ID.")] int runId)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (runId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Run ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PipelineTools));
        return ToolExecution.RunAsync(nameof(GetPipelineRun), requestId, logger, async () =>
        {
            var projectEscaped = Uri.EscapeDataString(project);
            var url =
                $"{projectEscaped}/_apis/pipelines/runs/{runId}?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var data = new JsonObject
            {
                ["project"] = project,
                ["run"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Retrieved pipeline run '{runId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }
}
