using System.ComponentModel;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace azure_devops.Tools;

[McpServerToolType]
public static class PullRequestTools
{
    [McpServerTool, Description("Add a new pull request discussion thread with a comment.")]
    public static Task<ToolResponse<JsonNode?>> AddPullRequestComment(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Pull request ID.")] int pullRequestId,
        [Description("Comment text content.")] string comment,
        [Description("Optional file path for file-thread comment (e.g. /src/Program.cs).")] string? filePath = null,
        [Description("Optional right file start line (1-based). Requires file path and rightFileStartOffset.")]
        int? rightFileStartLine = null,
        [Description("Optional right file start offset (1-based). Requires file path and rightFileStartLine.")]
        int? rightFileStartOffset = null,
        [Description("Must be true to execute write operation.")] bool confirm = false,
        [Description("Optional idempotency key echoed in logs and response metadata.")] string? idempotencyKey = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(repository))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository must be provided.", requestId));
        }

        if (pullRequestId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Pull request ID must be greater than zero.", requestId));
        }

        if (string.IsNullOrWhiteSpace(comment))
        {
            return Task.FromResult(ToolResponses.ValidationError("Comment must be provided.", requestId));
        }

        var hasAnyThreadContextInput = !string.IsNullOrWhiteSpace(filePath) ||
                                       rightFileStartLine.HasValue ||
                                       rightFileStartOffset.HasValue;

        if (hasAnyThreadContextInput)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !rightFileStartLine.HasValue || !rightFileStartOffset.HasValue)
            {
                return Task.FromResult(ToolResponses.ValidationError(
                    "When file thread context is provided, filePath, rightFileStartLine, and rightFileStartOffset are all required.",
                    requestId));
            }

            if (rightFileStartLine <= 0 || rightFileStartOffset <= 0)
            {
                return Task.FromResult(ToolResponses.ValidationError(
                    "rightFileStartLine and rightFileStartOffset must be greater than zero.",
                    requestId));
            }
        }

        var logger = loggerFactory.CreateLogger(nameof(PullRequestTools));
        return ToolExecution.RunAsync(nameof(AddPullRequestComment), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(AddPullRequestComment),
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
                ["comments"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["content"] = comment,
                        ["commentType"] = 1
                    }
                },
                ["status"] = 1
            };

            if (hasAnyThreadContextInput)
            {
                payload["threadContext"] = new JsonObject
                {
                    ["filePath"] = filePath!,
                    ["rightFileStart"] = new JsonObject
                    {
                        ["line"] = rightFileStartLine,
                        ["offset"] = rightFileStartOffset
                    },
                    ["rightFileEnd"] = new JsonObject
                    {
                        ["line"] = rightFileStartLine,
                        ["offset"] = rightFileStartOffset
                    }
                };
            }

            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pullRequests/{pullRequestId}/threads" +
                $"?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.PostJsonAsync(
                requestUri: url,
                payload: payload,
                requestId: requestId,
                headers: WriteToolPolicy.BuildHeaders(idempotencyKey));

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["pullRequestId"] = pullRequestId,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["thread"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Added pull request comment thread to PR '{pullRequestId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("List pull requests for a repository.")]
    public static Task<ToolResponse<JsonNode?>> ListPullRequests(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("PR status filter: active, completed, abandoned, or all.")] string status = "active",
        [Description("Optional reviewer descriptor or ID.")] string? reviewer = null,
        [Description("Maximum results, default 50 and max 200.")] int? top = null,
        [Description("Optional continuation token.")] string? continuationToken = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(repository))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PullRequestTools));
        return ToolExecution.RunAsync(nameof(ListPullRequests), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);

            var queryParts = new List<string>
            {
                $"searchCriteria.status={Uri.EscapeDataString(status)}",
                $"$top={normalizedTop}",
                $"api-version={AzureDevOpsOptions.ApiVersion}"
            };

            if (!string.IsNullOrWhiteSpace(reviewer))
            {
                queryParts.Add($"searchCriteria.reviewerId={Uri.EscapeDataString(reviewer)}");
            }

            if (!string.IsNullOrWhiteSpace(continuationToken))
            {
                queryParts.Add($"continuationToken={Uri.EscapeDataString(continuationToken)}");
            }

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pullrequests" +
                $"?{string.Join("&", queryParts)}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var pullRequests = apiResponse.Data?["value"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["status"] = status,
                ["reviewer"] = reviewer,
                ["pullRequests"] = pullRequests,
                ["count"] = pullRequests.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {pullRequests.Count} pull request(s).",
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

    [McpServerTool, Description("Get details for a pull request.")]
    public static Task<ToolResponse<JsonNode?>> GetPullRequest(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Pull request ID.")] int pullRequestId)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(repository))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository must be provided.", requestId));
        }

        if (pullRequestId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Pull request ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PullRequestTools));
        return ToolExecution.RunAsync(nameof(GetPullRequest), requestId, logger, async () =>
        {
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pullrequests/{pullRequestId}" +
                $"?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["pullRequest"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Retrieved pull request '{pullRequestId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("List discussion threads for a pull request.")]
    public static Task<ToolResponse<JsonNode?>> ListPullRequestThreads(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Pull request ID.")] int pullRequestId)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(repository))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository must be provided.", requestId));
        }

        if (pullRequestId <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Pull request ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(PullRequestTools));
        return ToolExecution.RunAsync(nameof(ListPullRequestThreads), requestId, logger, async () =>
        {
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pullRequests/{pullRequestId}/threads" +
                $"?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var threads = apiResponse.Data?["value"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["pullRequestId"] = pullRequestId,
                ["threads"] = threads,
                ["count"] = threads.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {threads.Count} thread(s) for pull request '{pullRequestId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }
}
