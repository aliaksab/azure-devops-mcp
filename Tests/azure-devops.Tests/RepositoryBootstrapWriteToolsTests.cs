using System.Text.Json;
using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;
using azure_devops.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace azure_devops.Tests;

public sealed class RepositoryBootstrapWriteToolsTests
{
    [Fact]
    public async Task CreateRepository_ReturnsPolicyDenied_WhenConfirmFalse()
    {
        var apiClient = new ScriptedApiClient();
        var gate = AllowingGate();

        var response = await RepositoriesTools.CreateRepository(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            name: "repo",
            confirm: false);

        Assert.False(response.Ok);
        Assert.Equal("policy_denied", response.Errors[0].Code);
    }

    [Fact]
    public async Task CreateRepository_ReturnsConflict_WhenRepositoryExists()
    {
        var apiClient = new ScriptedApiClient
        {
            Handler = _ => throw new AzureDevOpsApiException(
                code: "conflict",
                message: "exists",
                requestId: "req-conflict",
                statusCode: 409)
        };

        var response = await RepositoriesTools.CreateRepository(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            name: "repo",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("conflict", response.Errors[0].Code);
    }

    [Fact]
    public async Task CreateInitialCommit_BuildsPushPayload_ForTextAndBase64Files()
    {
        var apiClient = new ScriptedApiClient
        {
            ResponsePayload = new JsonObject { ["pushId"] = 7 }
        };

        var files = new List<RepositoryFileInput>
        {
            new()
            {
                Path = "/README.md",
                Content = "hello"
            },
            new()
            {
                Path = "/logo.bin",
                ContentBase64 = Convert.ToBase64String([1, 2, 3])
            }
        };

        var response = await RepositoriesTools.CreateInitialCommit(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            branchRef: "refs/heads/main",
            commitMessage: "init",
            files: files,
            setAsDefaultBranch: false,
            confirm: true,
            idempotencyKey: "idem-1");

        Assert.True(response.Ok);
        Assert.Equal("POST", apiClient.LastMethod);
        Assert.Equal("idem-1", apiClient.LastHeaders?["Idempotency-Key"]);

        var payload = Assert.IsType<JsonObject>(apiClient.LastPayload);
        var changes = payload["commits"]?[0]?["changes"]?.AsArray();
        Assert.NotNull(changes);
        Assert.Equal("rawtext", changes![0]?["newContent"]?["contentType"]?.GetValue<string>());
        Assert.Equal("base64encoded", changes[1]?["newContent"]?["contentType"]?.GetValue<string>());
    }

    [Fact]
    public async Task CreateRepositoryWithInitialCommit_ReturnsPartial_WhenCommitFails()
    {
        var step = 0;
        var apiClient = new ScriptedApiClient
        {
            Handler = call =>
            {
                step++;
                if (step == 1)
                {
                    return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
                    {
                        RequestId = call.RequestId,
                        Data = new JsonObject { ["id"] = "repo-1", ["name"] = "repo" },
                        DurationMs = 1
                    });
                }

                throw new AzureDevOpsApiException(
                    code: "request_failed",
                    message: "push failed",
                    requestId: call.RequestId,
                    statusCode: 400);
            }
        };

        var response = await RepositoriesTools.CreateRepositoryWithInitialCommit(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            name: "repo",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("request_failed", response.Errors[0].Code);
        Assert.True(response.Data?["partial"]?.GetValue<bool>());
        Assert.NotNull(response.Data?["repository"]);
        Assert.Null(response.Data?["initialCommit"]);
    }

    [Fact]
    public async Task SetDefaultBranch_ReturnsValidationError_ForInvalidRef()
    {
        var response = await RepositoriesTools.SetDefaultBranch(
            new ScriptedApiClient(),
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            branchRef: "main",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("validation_error", response.Errors[0].Code);
    }

    [Fact]
    public async Task SetDefaultBranch_SendsPatchPayload()
    {
        var apiClient = new ScriptedApiClient
        {
            ResponsePayload = new JsonObject { ["defaultBranch"] = "refs/heads/main" }
        };

        var response = await RepositoriesTools.SetDefaultBranch(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            branchRef: "refs/heads/main",
            confirm: true,
            idempotencyKey: "idem-2");

        Assert.True(response.Ok);
        Assert.Equal("PATCH", apiClient.LastMethod);
        Assert.Equal("application/json", apiClient.LastContentType);
        Assert.Equal("refs/heads/main", apiClient.LastPayload?["defaultBranch"]?.GetValue<string>());
        Assert.Equal("idem-2", apiClient.LastHeaders?["Idempotency-Key"]);
    }

    [Fact]
    public async Task CreateBranch_ResolvesFromRefAndCreatesPush()
    {
        var apiClient = new ScriptedApiClient
        {
            Handler = call =>
            {
                if (call.Method == "GET")
                {
                    return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
                    {
                        RequestId = call.RequestId,
                        Data = new JsonObject
                        {
                            ["value"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["objectId"] = "1111111111111111111111111111111111111111"
                                }
                            }
                        },
                        DurationMs = 1
                    });
                }

                return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
                {
                    RequestId = call.RequestId,
                    Data = new JsonObject { ["pushId"] = 9 },
                    DurationMs = 1
                });
            }
        };

        var response = await RepositoriesTools.CreateBranch(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            newBranchRef: "refs/heads/feature/x",
            fromRef: "refs/heads/main",
            confirm: true);

        Assert.True(response.Ok);
        var payload = Assert.IsType<JsonObject>(apiClient.LastPayload);
        Assert.Equal("1111111111111111111111111111111111111111", payload["refUpdates"]?[0]?["newObjectId"]?.GetValue<string>());
    }

    [Fact]
    public async Task CreateBranch_UsesFromObjectId_WhenProvided()
    {
        var apiClient = new ScriptedApiClient
        {
            ResponsePayload = new JsonObject { ["pushId"] = 10 }
        };

        var response = await RepositoriesTools.CreateBranch(
            apiClient,
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            newBranchRef: "refs/heads/feature/y",
            fromRef: "refs/heads/main",
            fromObjectId: "2222222222222222222222222222222222222222",
            confirm: true);

        Assert.True(response.Ok);
        Assert.Equal("POST", apiClient.LastMethod);
        var payload = Assert.IsType<JsonObject>(apiClient.LastPayload);
        Assert.Equal("2222222222222222222222222222222222222222", payload["refUpdates"]?[0]?["newObjectId"]?.GetValue<string>());
    }

    [Fact]
    public async Task CreateInitialCommit_ReturnsValidationError_ForInvalidFileContentMode()
    {
        var files = new List<RepositoryFileInput>
        {
            new()
            {
                Path = "/bad.txt",
                Content = "x",
                ContentBase64 = Convert.ToBase64String([1])
            }
        };

        var response = await RepositoriesTools.CreateInitialCommit(
            new ScriptedApiClient(),
            AllowingGate(),
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            branchRef: "refs/heads/main",
            commitMessage: "init",
            files: files,
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("validation_error", response.Errors[0].Code);
    }

    private static WriteSafetyGate AllowingGate()
    {
        return new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["proj"]
        });
    }

    private sealed class ScriptedApiClient : IAzureDevOpsApiClient
    {
        public Func<ApiCall, Task<AzureDevOpsApiResponse<JsonNode?>>>? Handler { get; init; }

        public JsonNode? ResponsePayload { get; init; } = new JsonObject();

        public string? LastMethod { get; private set; }

        public JsonNode? LastPayload { get; private set; }

        public string? LastContentType { get; private set; }

        public IReadOnlyDictionary<string, string>? LastHeaders { get; private set; }

        public Task<AzureDevOpsApiResponse<JsonNode?>> GetJsonAsync(
            string requestUri,
            string? requestId = null,
            CancellationToken cancellationToken = default)
        {
            var call = new ApiCall("GET", requestUri, requestId ?? "req-test", null, null, null);
            LastMethod = call.Method;
            return Execute(call);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PostJsonAsync(
            string requestUri,
            object payload,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            var node = payload switch
            {
                JsonNode jsonNode => jsonNode.DeepClone(),
                _ => JsonSerializer.SerializeToNode(payload)
            };

            var call = new ApiCall("POST", requestUri, requestId ?? "req-test", node, null, headers);
            LastMethod = call.Method;
            LastPayload = call.Payload;
            LastHeaders = headers;
            return Execute(call);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PatchJsonAsync(
            string requestUri,
            JsonNode payload,
            string contentType,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            var call = new ApiCall("PATCH", requestUri, requestId ?? "req-test", payload.DeepClone(), contentType, headers);
            LastMethod = call.Method;
            LastPayload = call.Payload;
            LastContentType = contentType;
            LastHeaders = headers;
            return Execute(call);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> DeleteJsonAsync(
            string requestUri,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            var call = new ApiCall("DELETE", requestUri, requestId ?? "req-test", null, null, headers);
            LastMethod = call.Method;
            LastHeaders = headers;
            return Execute(call);
        }

        private Task<AzureDevOpsApiResponse<JsonNode?>> Execute(ApiCall call)
        {
            if (Handler is not null)
            {
                return Handler(call);
            }

            return Task.FromResult(new AzureDevOpsApiResponse<JsonNode?>
            {
                Data = ResponsePayload?.DeepClone(),
                RequestId = call.RequestId,
                DurationMs = 1
            });
        }
    }

    private sealed record ApiCall(
        string Method,
        string RequestUri,
        string RequestId,
        JsonNode? Payload,
        string? ContentType,
        IReadOnlyDictionary<string, string>? Headers);
}
