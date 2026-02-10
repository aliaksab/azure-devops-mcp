using System.ComponentModel;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace azure_devops.Tools;

[McpServerToolType]
public static class WorkItemTools
{
    [McpServerTool, Description("Create a work item with required title and optional fields/relations.")]
    public static Task<ToolResponse<JsonNode?>> CreateWorkItem(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Work item type (e.g. Bug, Task, User Story).")] string workItemType,
        [Description("Work item title.")] string title,
        [Description("Optional additional fields keyed by field reference name (e.g. System.AssignedTo).")]
        Dictionary<string, JsonNode?>? fields = null,
        [Description("Optional relations array; each element should contain relation properties such as rel/url/attributes.")]
        JsonArray? relations = null,
        [Description("Must be true to execute write operation.")] bool confirm = false,
        [Description("Optional idempotency key echoed in logs and response metadata.")] string? idempotencyKey = null)
    {
        var requestId = Guid.NewGuid().ToString("N");

        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(workItemType))
        {
            return Task.FromResult(ToolResponses.ValidationError("Work item type must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Task.FromResult(ToolResponses.ValidationError("Title must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(WorkItemTools));
        return ToolExecution.RunAsync(nameof(CreateWorkItem), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(CreateWorkItem),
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

            var patch = new JsonArray
            {
                new JsonObject
                {
                    ["op"] = "add",
                    ["path"] = "/fields/System.Title",
                    ["value"] = title
                }
            };

            if (fields is not null)
            {
                foreach (var (fieldName, fieldValue) in fields)
                {
                    if (string.IsNullOrWhiteSpace(fieldName) ||
                        string.Equals(fieldName, "System.Title", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    patch.Add(new JsonObject
                    {
                        ["op"] = "add",
                        ["path"] = $"/fields/{fieldName}",
                        ["value"] = fieldValue?.DeepClone()
                    });
                }
            }

            if (relations is not null)
            {
                foreach (var relation in relations)
                {
                    if (relation is null)
                    {
                        continue;
                    }

                    patch.Add(new JsonObject
                    {
                        ["op"] = "add",
                        ["path"] = "/relations/-",
                        ["value"] = relation.DeepClone()
                    });
                }
            }

            var normalizedType = workItemType.StartsWith("$", StringComparison.Ordinal)
                ? workItemType
                : $"${workItemType}";

            var projectEscaped = Uri.EscapeDataString(project);
            var typeEscaped = Uri.EscapeDataString(normalizedType);
            var url =
                $"{projectEscaped}/_apis/wit/workitems/{typeEscaped}?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.PatchJsonAsync(
                requestUri: url,
                payload: patch,
                contentType: "application/json-patch+json",
                requestId: requestId,
                headers: WriteToolPolicy.BuildHeaders(idempotencyKey));

            var data = new JsonObject
            {
                ["project"] = project,
                ["workItemType"] = workItemType,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["workItem"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Created work item in project '{project}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("Get a work item by ID.")]
    public static Task<ToolResponse<JsonNode?>> GetWorkItem(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Work item numeric ID.")] int id,
        [Description("Include work item relations in the response.")] bool expandRelations = true)
    {
        var requestId = Guid.NewGuid().ToString("N");

        if (id <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Work item ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(WorkItemTools));
        return ToolExecution.RunAsync(nameof(GetWorkItem), requestId, logger, async () =>
        {
            var expand = expandRelations ? "relations" : "fields";
            var url =
                $"_apis/wit/workitems/{id}?$expand={expand}&api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var data = new JsonObject
            {
                ["workItem"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Retrieved work item '{id}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("Run a WIQL query and return matching work item references.")]
    public static Task<ToolResponse<JsonNode?>> QueryWorkItems(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("WIQL query text.")] string wiql,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
    {
        var requestId = Guid.NewGuid().ToString("N");

        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(wiql))
        {
            return Task.FromResult(ToolResponses.ValidationError("WIQL must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(WorkItemTools));
        return ToolExecution.RunAsync(nameof(QueryWorkItems), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);

            var url =
                $"{projectEscaped}/_apis/wit/wiql?$top={normalizedTop}&api-version={AzureDevOpsOptions.ApiVersion}";

            var payload = new
            {
                query = wiql
            };

            var apiResponse = await apiClient.PostJsonAsync(url, payload, requestId);
            var workItems = apiResponse.Data?["workItems"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["project"] = project,
                ["workItems"] = workItems,
                ["queryType"] = apiResponse.Data?["queryType"]?.DeepClone(),
                ["queryResultType"] = apiResponse.Data?["queryResultType"]?.DeepClone(),
                ["count"] = workItems.Count
            };

            return ToolResponses.Success(
                summary: $"WIQL query returned {workItems.Count} work item reference(s).",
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

    [McpServerTool, Description("Get work item relations only.")]
    public static Task<ToolResponse<JsonNode?>> GetWorkItemRelations(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Work item numeric ID.")] int id)
    {
        var requestId = Guid.NewGuid().ToString("N");

        if (id <= 0)
        {
            return Task.FromResult(ToolResponses.ValidationError("Work item ID must be greater than zero.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(WorkItemTools));
        return ToolExecution.RunAsync(nameof(GetWorkItemRelations), requestId, logger, async () =>
        {
            var url =
                $"_apis/wit/workitems/{id}?$expand=relations&api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var relations = apiResponse.Data?["relations"]?.DeepClone() as JsonArray ?? [];

            var data = new JsonObject
            {
                ["id"] = id,
                ["relations"] = relations,
                ["count"] = relations.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {relations.Count} relation(s) for work item '{id}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }
}
