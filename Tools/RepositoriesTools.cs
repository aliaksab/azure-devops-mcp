using System.ComponentModel;
using System.Text;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace azure_devops.Tools;

[McpServerToolType]
public static class RepositoriesTools
{
    private const string ZeroObjectId = "0000000000000000000000000000000000000000";
    private const string DefaultBootstrapBranch = "refs/heads/main";

    private static readonly IReadOnlyDictionary<string, string> GitignoreTemplateCatalog =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dotnet"] = """
                        bin/
                        obj/
                        *.user
                        *.suo
                        .vs/
                        """,
            ["node"] = """
                       node_modules/
                       dist/
                       npm-debug.log*
                       .env
                       """,
            ["python"] = """
                         __pycache__/
                         *.py[cod]
                         .venv/
                         .pytest_cache/
                         """
        };

    private const string MitLicenseText = """
                                          MIT License

                                          Copyright (c) [year] [fullname]

                                          Permission is hereby granted, free of charge, to any person obtaining a copy
                                          of this software and associated documentation files (the "Software"), to deal
                                          in the Software without restriction, including without limitation the rights
                                          to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
                                          copies of the Software, and to permit persons to whom the Software is
                                          furnished to do so, subject to the following conditions:

                                          The above copyright notice and this permission notice shall be included in all
                                          copies or substantial portions of the Software.

                                          THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
                                          IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
                                          FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
                                          AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
                                          LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
                                          OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
                                          SOFTWARE.
                                          """;

    public static Task<ToolResponse<JsonNode?>> ListProjectsCore(
        IAzureDevOpsApiClient apiClient,
        ILogger logger,
        int? top = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        return ToolExecution.RunAsync(nameof(ListProjectsCore), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var url = $"_apis/projects?$top={normalizedTop}&api-version={AzureDevOpsOptions.ApiVersion}";
            var apiResponse = await apiClient.GetJsonAsync(url, requestId);

            var projects = ExtractValueArray(apiResponse.Data);
            var data = new JsonObject
            {
                ["projects"] = projects,
                ["count"] = projects.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {projects.Count} project(s).",
                data: data,
                requestId: apiResponse.RequestId,
                paging: BuildPaging(normalizedTop, apiResponse.ContinuationToken));
        });
    }

    public static Task<ToolResponse<JsonNode?>> ListRepositoriesCore(
        IAzureDevOpsApiClient apiClient,
        ILogger logger,
        string project,
        int? top = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        return ToolExecution.RunAsync(nameof(ListRepositoriesCore), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var url =
                $"{projectEscaped}/_apis/git/repositories?$top={normalizedTop}&api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var repositories = ExtractValueArray(apiResponse.Data);
            var data = new JsonObject
            {
                ["project"] = project,
                ["repositories"] = repositories,
                ["count"] = repositories.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {repositories.Count} repository(ies) for project '{project}'.",
                data: data,
                requestId: apiResponse.RequestId,
                paging: BuildPaging(normalizedTop, apiResponse.ContinuationToken));
        });
    }

    public static Task<ToolResponse<JsonNode?>> ListBranchesCore(
        IAzureDevOpsApiClient apiClient,
        ILogger logger,
        string project,
        string repository,
        int? top = null)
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

        return ToolExecution.RunAsync(nameof(ListBranchesCore), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/refs" +
                $"?filter=heads/&$top={normalizedTop}&api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var branches = ExtractValueArray(apiResponse.Data);

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["branches"] = branches,
                ["count"] = branches.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {branches.Count} branch(es) for repository '{repository}'.",
                data: data,
                requestId: apiResponse.RequestId,
                paging: BuildPaging(normalizedTop, apiResponse.ContinuationToken));
        });
    }

    public static Task<ToolResponse<JsonNode?>> ListItemsCore(
        IAzureDevOpsApiClient apiClient,
        ILogger logger,
        string project,
        string repository,
        string? path = "/",
        bool recursive = false,
        int? top = null)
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

        path ??= "/";

        return ToolExecution.RunAsync(nameof(ListItemsCore), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var scopePath = Uri.EscapeDataString(path);
            var recursionLevel = recursive ? "Full" : "OneLevel";

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/items" +
                $"?scopePath={scopePath}&recursionLevel={recursionLevel}&$top={normalizedTop}" +
                $"&includeContentMetadata=true&api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var items = ExtractValueArray(apiResponse.Data);

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["path"] = path,
                ["recursive"] = recursive,
                ["items"] = items,
                ["count"] = items.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {items.Count} item(s) from '{path}'.",
                data: data,
                requestId: apiResponse.RequestId,
                paging: BuildPaging(normalizedTop, apiResponse.ContinuationToken));
        });
    }

    public static Task<ToolResponse<JsonNode?>> GetFileContentCore(
        IAzureDevOpsApiClient apiClient,
        ILogger logger,
        AzureDevOpsOptions options,
        string project,
        string repository,
        string path,
        string? branch = null)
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

        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(ToolResponses.ValidationError("Path must be provided.", requestId));
        }

        return ToolExecution.RunAsync(nameof(GetFileContentCore), requestId, logger, async () =>
        {
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var scopePath = Uri.EscapeDataString(path);

            var queryParts = new List<string>
            {
                $"path={scopePath}",
                "includeContent=true",
                "includeContentMetadata=true",
                "resolveLfs=true"
            };

            if (!string.IsNullOrWhiteSpace(branch))
            {
                queryParts.Add($"versionDescriptor.version={Uri.EscapeDataString(branch)}");
                queryParts.Add("versionDescriptor.versionType=branch");
            }

            queryParts.Add($"api-version={AzureDevOpsOptions.ApiVersion}");

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/items" +
                $"?{string.Join("&", queryParts)}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var itemNode = GetItemNode(apiResponse.Data);

            if (itemNode is null)
            {
                return ToolResponses.Error(
                    code: "not_found",
                    message: $"No file content found for '{path}'.",
                    requestId: apiResponse.RequestId,
                    details: new { project, repository, path, branch });
            }

            var content = itemNode["content"]?.GetValue<string>() ?? string.Empty;
            var explicitBinary = itemNode["isBinary"]?.GetValue<bool>() == true;
            var isBinary = explicitBinary || IsLikelyBinary(content);
            var contentType = itemNode["contentMetadata"]?["contentType"]?.GetValue<string>();

            if (isBinary)
            {
                var binaryData = new JsonObject
                {
                    ["project"] = project,
                    ["repository"] = repository,
                    ["path"] = path,
                    ["branch"] = branch,
                    ["isBinary"] = true,
                    ["contentType"] = contentType,
                    ["content"] = null,
                    ["truncated"] = false
                };

                return ToolResponses.Success(
                    summary: $"File '{path}' appears binary; returning metadata only.",
                    data: binaryData,
                    requestId: apiResponse.RequestId);
            }

            var contentBytes = Encoding.UTF8.GetByteCount(content);
            var truncatedContent = TruncateToUtf8ByteLimit(content, options.MaxFileContentBytes, out var truncated);
            var returnedBytes = Encoding.UTF8.GetByteCount(truncatedContent);

            var fileData = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["path"] = path,
                ["branch"] = branch,
                ["isBinary"] = false,
                ["contentType"] = contentType,
                ["content"] = truncatedContent,
                ["contentBytes"] = returnedBytes,
                ["originalContentBytes"] = contentBytes,
                ["maxBytes"] = options.MaxFileContentBytes,
                ["truncated"] = truncated
            };

            var summary = truncated
                ? $"Retrieved file '{path}' with truncation at {options.MaxFileContentBytes} bytes."
                : $"Retrieved file '{path}'.";

            return ToolResponses.Success(summary, fileData, apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("Create a new Git repository in a project.")]
    public static Task<ToolResponse<JsonNode?>> CreateRepository(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name.")] string name,
        [Description("Must be true to execute write operation.")] bool confirm = false,
        [Description("Optional idempotency key echoed in logs and response metadata.")] string? idempotencyKey = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository name must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(CreateRepository), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(CreateRepository),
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

            var apiResponse = await CreateRepositoryCoreAsync(
                apiClient,
                project,
                name,
                requestId,
                idempotencyKey);

            var data = new JsonObject
            {
                ["project"] = project,
                ["name"] = name,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["repository"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Created repository '{name}' in project '{project}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("Create the initial commit in a repository.")]
    public static Task<ToolResponse<JsonNode?>> CreateInitialCommit(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Target branch ref (e.g. refs/heads/main).")] string branchRef,
        [Description("Commit message for the initial commit.")] string commitMessage,
        [Description("Files to include in initial commit.")] List<RepositoryFileInput> files,
        [Description("Set branch as repository default branch after commit.")] bool setAsDefaultBranch = false,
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

        if (!IsBranchRef(branchRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("branchRef must start with 'refs/heads/'.", requestId));
        }

        if (string.IsNullOrWhiteSpace(commitMessage))
        {
            return Task.FromResult(ToolResponses.ValidationError("Commit message must be provided.", requestId));
        }

        var validationError = ValidateRepositoryFiles(files);
        if (validationError is not null)
        {
            return Task.FromResult(ToolResponses.ValidationError(validationError, requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(CreateInitialCommit), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(CreateInitialCommit),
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

            var pushResponse = await CreateInitialCommitCoreAsync(
                apiClient,
                project,
                repository,
                branchRef,
                commitMessage,
                files,
                requestId,
                idempotencyKey);

            JsonNode? defaultBranchResponse = null;
            if (setAsDefaultBranch)
            {
                var patchResponse = await SetDefaultBranchCoreAsync(
                    apiClient,
                    project,
                    repository,
                    branchRef,
                    requestId,
                    idempotencyKey);
                defaultBranchResponse = patchResponse.Data?.DeepClone();
            }

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["branchRef"] = branchRef,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["setAsDefaultBranch"] = setAsDefaultBranch,
                ["push"] = pushResponse.Data?.DeepClone(),
                ["defaultBranchUpdate"] = defaultBranchResponse
            };

            return ToolResponses.Success(
                summary: $"Created initial commit on '{branchRef}' for repository '{repository}'.",
                data: data,
                requestId: pushResponse.RequestId);
        });
    }

    [McpServerTool, Description("Create a repository and bootstrap it with an initial commit.")]
    public static Task<ToolResponse<JsonNode?>> CreateRepositoryWithInitialCommit(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name.")] string name,
        [Description("Target branch ref (e.g. refs/heads/main).")] string branchRef = DefaultBootstrapBranch,
        [Description("Commit message for the initial commit.")] string commitMessage = "Initial commit",
        [Description("Include /README.md bootstrap file.")] bool includeReadme = true,
        [Description("Optional built-in .gitignore template key (dotnet, node, python).")]
        string? gitignoreTemplate = null,
        [Description("Optional license kind. Supported in phase 1: MIT.")]
        string? licenseKind = "MIT",
        [Description("Optional additional files to include in bootstrap commit.")]
        List<RepositoryFileInput>? files = null,
        [Description("Set branch as repository default branch after commit.")] bool setAsDefaultBranch = true,
        [Description("Must be true to execute write operation.")] bool confirm = false,
        [Description("Optional idempotency key echoed in logs and response metadata.")] string? idempotencyKey = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(project))
        {
            return Task.FromResult(ToolResponses.ValidationError("Project must be provided.", requestId));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolResponses.ValidationError("Repository name must be provided.", requestId));
        }

        if (!IsBranchRef(branchRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("branchRef must start with 'refs/heads/'.", requestId));
        }

        if (string.IsNullOrWhiteSpace(commitMessage))
        {
            return Task.FromResult(ToolResponses.ValidationError("Commit message must be provided.", requestId));
        }

        if (!string.IsNullOrWhiteSpace(licenseKind) &&
            !string.Equals(licenseKind, "MIT", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(ToolResponses.ValidationError("Only MIT license is supported in phase 1.", requestId));
        }

        var bootstrapFiles = BuildBootstrapFiles(
            repositoryName: name,
            includeReadme: includeReadme,
            gitignoreTemplate: gitignoreTemplate,
            licenseKind: licenseKind,
            additionalFiles: files);

        var validationError = ValidateRepositoryFiles(bootstrapFiles);
        if (validationError is not null)
        {
            return Task.FromResult(ToolResponses.ValidationError(validationError, requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(CreateRepositoryWithInitialCommit), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(CreateRepositoryWithInitialCommit),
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

            var repositoryResponse = await CreateRepositoryCoreAsync(
                apiClient,
                project,
                name,
                requestId,
                idempotencyKey);

            try
            {
                var pushResponse = await CreateInitialCommitCoreAsync(
                    apiClient,
                    project,
                    name,
                    branchRef,
                    commitMessage,
                    bootstrapFiles,
                    requestId,
                    idempotencyKey);

                JsonNode? defaultBranchUpdate = null;
                if (setAsDefaultBranch)
                {
                    var setBranchResponse = await SetDefaultBranchCoreAsync(
                        apiClient,
                        project,
                        name,
                        branchRef,
                        requestId,
                        idempotencyKey);
                    defaultBranchUpdate = setBranchResponse.Data?.DeepClone();
                }

                var successData = new JsonObject
                {
                    ["project"] = project,
                    ["name"] = name,
                    ["branchRef"] = branchRef,
                    ["setAsDefaultBranch"] = setAsDefaultBranch,
                    ["operationExecuted"] = true,
                    ["partial"] = false,
                    ["idempotencyKey"] = idempotencyKey,
                    ["repository"] = repositoryResponse.Data?.DeepClone(),
                    ["initialCommit"] = pushResponse.Data?.DeepClone(),
                    ["defaultBranchUpdate"] = defaultBranchUpdate
                };

                return ToolResponses.Success(
                    summary: $"Created repository '{name}' with initial commit on '{branchRef}'.",
                    data: successData,
                    requestId: requestId);
            }
            catch (AzureDevOpsApiException ex)
            {
                var partialData = new JsonObject
                {
                    ["project"] = project,
                    ["name"] = name,
                    ["branchRef"] = branchRef,
                    ["setAsDefaultBranch"] = setAsDefaultBranch,
                    ["operationExecuted"] = false,
                    ["partial"] = true,
                    ["idempotencyKey"] = idempotencyKey,
                    ["repository"] = repositoryResponse.Data?.DeepClone(),
                    ["initialCommit"] = null
                };

                return ToolResponses.ErrorWithData(
                    code: ex.Code,
                    message: "Repository was created, but initial commit/bootstrap failed.",
                    requestId: ex.RequestId,
                    details: new
                    {
                        statusCode = ex.StatusCode,
                        retryAfter = ex.RetryAfter,
                        responseBody = ex.ResponseBody
                    },
                    data: partialData);
            }
        });
    }

    [McpServerTool, Description("Set a repository default branch.")]
    public static Task<ToolResponse<JsonNode?>> SetDefaultBranch(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Branch ref to set as default (e.g. refs/heads/main).")] string branchRef,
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

        if (!IsBranchRef(branchRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("branchRef must start with 'refs/heads/'.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(SetDefaultBranch), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(SetDefaultBranch),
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

            var apiResponse = await SetDefaultBranchCoreAsync(
                apiClient,
                project,
                repository,
                branchRef,
                requestId,
                idempotencyKey);

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["branchRef"] = branchRef,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["repositoryConfig"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Set default branch for repository '{repository}' to '{branchRef}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("Create a new branch from a source ref or commit object ID.")]
    public static Task<ToolResponse<JsonNode?>> CreateBranch(
        IAzureDevOpsApiClient apiClient,
        IWriteSafetyGate writeSafetyGate,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("New branch ref (e.g. refs/heads/feature/demo).")] string newBranchRef,
        [Description("Optional source branch ref (e.g. refs/heads/main).")] string? fromRef = null,
        [Description("Optional source commit object ID. Preferred over fromRef when both are provided.")]
        string? fromObjectId = null,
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

        if (!IsBranchRef(newBranchRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("newBranchRef must start with 'refs/heads/'.", requestId));
        }

        if (string.IsNullOrWhiteSpace(fromObjectId) && string.IsNullOrWhiteSpace(fromRef))
        {
            return Task.FromResult(ToolResponses.ValidationError(
                "Either fromObjectId or fromRef must be provided.",
                requestId));
        }

        if (!string.IsNullOrWhiteSpace(fromRef) && !IsBranchRef(fromRef))
        {
            return Task.FromResult(ToolResponses.ValidationError("fromRef must start with 'refs/heads/'.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(CreateBranch), requestId, logger, async () =>
        {
            var denied = WriteToolPolicy.EvaluateOrDeny(
                operation: nameof(CreateBranch),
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

            var sourceObjectId = fromObjectId;
            if (string.IsNullOrWhiteSpace(sourceObjectId))
            {
                sourceObjectId = await ResolveRefToObjectIdAsync(
                    apiClient,
                    project,
                    repository,
                    fromRef!,
                    requestId);
            }

            var apiResponse = await CreateBranchCoreAsync(
                apiClient,
                project,
                repository,
                newBranchRef,
                sourceObjectId!,
                requestId,
                idempotencyKey);

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["newBranchRef"] = newBranchRef,
                ["fromRef"] = fromRef,
                ["fromObjectId"] = sourceObjectId,
                ["operationExecuted"] = true,
                ["idempotencyKey"] = idempotencyKey,
                ["push"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Created branch '{newBranchRef}' in repository '{repository}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    [McpServerTool, Description("List Git commits for a repository in a project.")]
    public static Task<ToolResponse<JsonNode?>> ListCommits(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Optional branch name (e.g., 'main').")] string? branch = null,
        [Description("Maximum results, default 50 and max 200.")] int? top = null)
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

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(ListCommits), requestId, logger, async () =>
        {
            var normalizedTop = ToolExecution.NormalizeTop(top);
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);

            var queryParts = new List<string>
            {
                $"searchCriteria.$top={normalizedTop}",
                $"api-version={AzureDevOpsOptions.ApiVersion}"
            };

            if (!string.IsNullOrWhiteSpace(branch))
            {
                queryParts.Add($"searchCriteria.itemVersion.versionType=branch");
                queryParts.Add($"searchCriteria.itemVersion.version={Uri.EscapeDataString(branch)}");
            }

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/commits" +
                $"?{string.Join("&", queryParts)}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var commits = ExtractValueArray(apiResponse.Data);

            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["branch"] = branch,
                ["commits"] = commits,
                ["count"] = commits.Count
            };

            return ToolResponses.Success(
                summary: $"Retrieved {commits.Count} commit(s).",
                data: data,
                requestId: apiResponse.RequestId,
                paging: BuildPaging(normalizedTop, apiResponse.ContinuationToken));
        });
    }

    [McpServerTool, Description("Get commit details by commit ID for a repository.")]
    public static Task<ToolResponse<JsonNode?>> GetCommit(
        IAzureDevOpsApiClient apiClient,
        ILoggerFactory loggerFactory,
        [Description("Azure DevOps project name or ID.")] string project,
        [Description("Repository name or ID.")] string repository,
        [Description("Commit SHA ID.")] string commitId)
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

        if (string.IsNullOrWhiteSpace(commitId))
        {
            return Task.FromResult(ToolResponses.ValidationError("Commit ID must be provided.", requestId));
        }

        var logger = loggerFactory.CreateLogger(nameof(RepositoriesTools));
        return ToolExecution.RunAsync(nameof(GetCommit), requestId, logger, async () =>
        {
            var projectEscaped = Uri.EscapeDataString(project);
            var repositoryEscaped = Uri.EscapeDataString(repository);
            var commitEscaped = Uri.EscapeDataString(commitId);

            var url =
                $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/commits/{commitEscaped}" +
                $"?api-version={AzureDevOpsOptions.ApiVersion}";

            var apiResponse = await apiClient.GetJsonAsync(url, requestId);
            var data = new JsonObject
            {
                ["project"] = project,
                ["repository"] = repository,
                ["commit"] = apiResponse.Data?.DeepClone()
            };

            return ToolResponses.Success(
                summary: $"Retrieved commit '{commitId}'.",
                data: data,
                requestId: apiResponse.RequestId);
        });
    }

    private static async Task<AzureDevOpsApiResponse<JsonNode?>> CreateRepositoryCoreAsync(
        IAzureDevOpsApiClient apiClient,
        string project,
        string name,
        string requestId,
        string? idempotencyKey)
    {
        var projectEscaped = Uri.EscapeDataString(project);
        var url = $"{projectEscaped}/_apis/git/repositories?api-version={AzureDevOpsOptions.ApiVersion}";

        var payload = new JsonObject
        {
            ["name"] = name,
            ["project"] = new JsonObject
            {
                ["name"] = project
            }
        };

        return await apiClient.PostJsonAsync(
            requestUri: url,
            payload: payload,
            requestId: requestId,
            headers: WriteToolPolicy.BuildHeaders(idempotencyKey));
    }

    private static async Task<AzureDevOpsApiResponse<JsonNode?>> CreateInitialCommitCoreAsync(
        IAzureDevOpsApiClient apiClient,
        string project,
        string repository,
        string branchRef,
        string commitMessage,
        IReadOnlyList<RepositoryFileInput> files,
        string requestId,
        string? idempotencyKey)
    {
        var changes = new JsonArray();
        foreach (var file in files)
        {
            var usesBase64 = file.ContentBase64 is not null;
            var contentType = usesBase64 ? "base64encoded" : "rawtext";
            var content = usesBase64 ? file.ContentBase64 : file.Content;
            var changeType = file.Overwrite ? "edit" : "add";

            changes.Add(new JsonObject
            {
                ["changeType"] = changeType,
                ["item"] = new JsonObject
                {
                    ["path"] = file.Path
                },
                ["newContent"] = new JsonObject
                {
                    ["content"] = content,
                    ["contentType"] = contentType
                }
            });
        }

        var payload = new JsonObject
        {
            ["refUpdates"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = branchRef,
                    ["oldObjectId"] = ZeroObjectId
                }
            },
            ["commits"] = new JsonArray
            {
                new JsonObject
                {
                    ["comment"] = commitMessage,
                    ["changes"] = changes
                }
            }
        };

        var projectEscaped = Uri.EscapeDataString(project);
        var repositoryEscaped = Uri.EscapeDataString(repository);
        var url =
            $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pushes?api-version={AzureDevOpsOptions.ApiVersion}";

        return await apiClient.PostJsonAsync(
            requestUri: url,
            payload: payload,
            requestId: requestId,
            headers: WriteToolPolicy.BuildHeaders(idempotencyKey));
    }

    private static async Task<AzureDevOpsApiResponse<JsonNode?>> SetDefaultBranchCoreAsync(
        IAzureDevOpsApiClient apiClient,
        string project,
        string repository,
        string branchRef,
        string requestId,
        string? idempotencyKey)
    {
        var payload = new JsonObject
        {
            ["defaultBranch"] = branchRef
        };

        var projectEscaped = Uri.EscapeDataString(project);
        var repositoryEscaped = Uri.EscapeDataString(repository);
        var url =
            $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}?api-version={AzureDevOpsOptions.ApiVersion}";

        return await apiClient.PatchJsonAsync(
            requestUri: url,
            payload: payload,
            contentType: "application/json",
            requestId: requestId,
            headers: WriteToolPolicy.BuildHeaders(idempotencyKey));
    }

    private static async Task<string> ResolveRefToObjectIdAsync(
        IAzureDevOpsApiClient apiClient,
        string project,
        string repository,
        string fromRef,
        string requestId)
    {
        var projectEscaped = Uri.EscapeDataString(project);
        var repositoryEscaped = Uri.EscapeDataString(repository);
        var fromRefEscaped = Uri.EscapeDataString(fromRef);
        var url =
            $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/refs" +
            $"?filter={fromRefEscaped}&api-version={AzureDevOpsOptions.ApiVersion}";

        var refsResponse = await apiClient.GetJsonAsync(url, requestId);
        var refs = refsResponse.Data?["value"] as JsonArray;
        var objectId = refs?.FirstOrDefault()?["objectId"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(objectId))
        {
            throw new AzureDevOpsApiException(
                code: "not_found",
                message: $"Source ref '{fromRef}' was not found.",
                requestId: requestId);
        }

        return objectId;
    }

    private static async Task<AzureDevOpsApiResponse<JsonNode?>> CreateBranchCoreAsync(
        IAzureDevOpsApiClient apiClient,
        string project,
        string repository,
        string newBranchRef,
        string sourceObjectId,
        string requestId,
        string? idempotencyKey)
    {
        var payload = new JsonObject
        {
            ["refUpdates"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = newBranchRef,
                    ["oldObjectId"] = ZeroObjectId,
                    ["newObjectId"] = sourceObjectId
                }
            }
        };

        var projectEscaped = Uri.EscapeDataString(project);
        var repositoryEscaped = Uri.EscapeDataString(repository);
        var url =
            $"{projectEscaped}/_apis/git/repositories/{repositoryEscaped}/pushes?api-version={AzureDevOpsOptions.ApiVersion}";

        return await apiClient.PostJsonAsync(
            requestUri: url,
            payload: payload,
            requestId: requestId,
            headers: WriteToolPolicy.BuildHeaders(idempotencyKey));
    }

    private static List<RepositoryFileInput> BuildBootstrapFiles(
        string repositoryName,
        bool includeReadme,
        string? gitignoreTemplate,
        string? licenseKind,
        IReadOnlyList<RepositoryFileInput>? additionalFiles)
    {
        var mergedByPath = new Dictionary<string, RepositoryFileInput>(StringComparer.Ordinal);

        if (includeReadme)
        {
            mergedByPath["/README.md"] = new RepositoryFileInput
            {
                Path = "/README.md",
                Content = $"# {repositoryName}\n"
            };
        }

        if (!string.IsNullOrWhiteSpace(gitignoreTemplate))
        {
            mergedByPath["/.gitignore"] = new RepositoryFileInput
            {
                Path = "/.gitignore",
                Content = ResolveGitignoreTemplate(gitignoreTemplate)
            };
        }

        if (!string.IsNullOrWhiteSpace(licenseKind) &&
            string.Equals(licenseKind, "MIT", StringComparison.OrdinalIgnoreCase))
        {
            mergedByPath["/LICENSE"] = new RepositoryFileInput
            {
                Path = "/LICENSE",
                Content = MitLicenseText
            };
        }

        if (additionalFiles is not null)
        {
            foreach (var file in additionalFiles)
            {
                if (file is null || string.IsNullOrWhiteSpace(file.Path))
                {
                    continue;
                }

                mergedByPath[file.Path] = file;
            }
        }

        return mergedByPath.Values.ToList();
    }

    private static string ResolveGitignoreTemplate(string templateKey)
    {
        return GitignoreTemplateCatalog.TryGetValue(templateKey, out var content)
            ? content
            : string.Empty;
    }

    private static string? ValidateRepositoryFiles(IReadOnlyList<RepositoryFileInput>? files)
    {
        if (files is null || files.Count == 0)
        {
            return "At least one file must be provided for the initial commit.";
        }

        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            if (string.IsNullOrWhiteSpace(file.Path) || !file.Path.StartsWith("/", StringComparison.Ordinal))
            {
                return $"File at index {i} must have an absolute repository path starting with '/'.";
            }

            var hasTextContent = file.Content is not null;
            var hasBase64Content = file.ContentBase64 is not null;
            if (hasTextContent == hasBase64Content)
            {
                return $"File '{file.Path}' must specify exactly one of Content or ContentBase64.";
            }

            if (hasBase64Content)
            {
                try
                {
                    _ = Convert.FromBase64String(file.ContentBase64!);
                }
                catch (FormatException)
                {
                    return $"File '{file.Path}' has invalid base64 content.";
                }
            }
        }

        return null;
    }

    private static bool IsBranchRef(string? branchRef)
    {
        return !string.IsNullOrWhiteSpace(branchRef) &&
               branchRef.StartsWith("refs/heads/", StringComparison.OrdinalIgnoreCase);
    }

    private static PagingMeta BuildPaging(int top, string? continuationToken)
    {
        return new PagingMeta
        {
            Top = top,
            ContinuationToken = continuationToken,
            HasMore = !string.IsNullOrWhiteSpace(continuationToken)
        };
    }

    private static JsonArray ExtractValueArray(JsonNode? root)
    {
        var value = root?["value"] as JsonArray;
        return value?.DeepClone().AsArray() ?? [];
    }

    private static JsonNode? GetItemNode(JsonNode? root)
    {
        if (root is JsonObject objectNode && objectNode["content"] is not null)
        {
            return objectNode;
        }

        if (root?["value"] is JsonArray array && array.Count > 0)
        {
            return array[0]?.DeepClone();
        }

        return null;
    }

    private static bool IsLikelyBinary(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return false;
        }

        if (content.IndexOf('\0') >= 0)
        {
            return true;
        }

        var sampleLength = Math.Min(content.Length, 512);
        var controlCharCount = 0;

        for (var i = 0; i < sampleLength; i++)
        {
            var c = content[i];
            if (char.IsControl(c) && c is not '\r' and not '\n' and not '\t')
            {
                controlCharCount++;
            }
        }

        return controlCharCount > sampleLength * 0.2;
    }

    private static string TruncateToUtf8ByteLimit(string content, int maxBytes, out bool truncated)
    {
        if (Encoding.UTF8.GetByteCount(content) <= maxBytes)
        {
            truncated = false;
            return content;
        }

        var low = 0;
        var high = content.Length;

        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            var byteCount = Encoding.UTF8.GetByteCount(content.AsSpan(0, mid));
            if (byteCount <= maxBytes)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        truncated = true;
        return content[..low];
    }
}
