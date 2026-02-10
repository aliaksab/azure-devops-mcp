using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace azure_devops.Tools;

[McpServerToolType]
public static class AzureDevOpsTools
{
    [McpServerTool, Description("List all Azure DevOps projects in the configured organization.")]
    public static async Task<object> ListProjects(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        AzureDevOpsOptions options,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
    {
        var logger = loggerFactory.CreateLogger(nameof(AzureDevOpsTools));
        var response = await RepositoriesTools.ListProjectsCore(apiClient, logger, top);
        return ToClientOutput(response, options.LegacyTextOutput);
    }

    [McpServerTool, Description("List all Git repositories for a project in Azure DevOps.")]
    public static async Task<object> ListRepositories(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        AzureDevOpsOptions options,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
    {
        var logger = loggerFactory.CreateLogger(nameof(AzureDevOpsTools));
        var response = await RepositoriesTools.ListRepositoriesCore(apiClient, logger, project, top);
        return ToClientOutput(response, options.LegacyTextOutput);
    }

    [McpServerTool, Description("List Git branches for a repository in a project.")]
    public static async Task<object> ListBranches(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        AzureDevOpsOptions options,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
    {
        var logger = loggerFactory.CreateLogger(nameof(AzureDevOpsTools));
        var response = await RepositoriesTools.ListBranchesCore(apiClient, logger, project, repository, top);
        return ToClientOutput(response, options.LegacyTextOutput);
    }

    [McpServerTool, Description("List items (files and folders) in an Azure DevOps Git repository at a given path.")]
    public static async Task<object> ListItems(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        AzureDevOpsOptions options,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Path in the repository (e.g. '/src'). Defaults to '/'.")] string? path = "/",
        [Description("Whether to recurse into subfolders. Defaults to false.")] bool recursive = false,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
    {
        var logger = loggerFactory.CreateLogger(nameof(AzureDevOpsTools));
        var response = await RepositoriesTools.ListItemsCore(apiClient, logger, project, repository, path, recursive, top);
        return ToClientOutput(response, options.LegacyTextOutput);
    }

    [McpServerTool, Description("Get the text content of a file in an Azure DevOps Git repository.")]
    public static async Task<object> GetFileContent(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        AzureDevOpsOptions options,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Path to the file, e.g. '/src/Program.cs'.")] string path,
        [Description("Optional branch name (e.g. 'main'). If omitted, default branch is used.")]
        string? branch = null)
    {
        var logger = loggerFactory.CreateLogger(nameof(AzureDevOpsTools));
        var response = await RepositoriesTools.GetFileContentCore(apiClient, logger, options, project, repository, path, branch);
        return ToClientOutput(response, options.LegacyTextOutput);
    }

    private static object ToClientOutput(ToolResponse<JsonNode?> response, bool legacyTextOutput)
    {
        if (!legacyTextOutput)
        {
            return response;
        }

        if (!response.Ok)
        {
            return $"ERROR: {response.Summary}\nRequestId: {response.Meta.RequestId}";
        }

        var payload = response.Data?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "{}";
        return $"{response.Summary}\n{payload}";
    }
}
