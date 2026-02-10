using System.Text.Json.Nodes;
using System.Text.Json;
using azure_devops.Configuration;
using azure_devops.Services;
using azure_devops.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace azure_devops.Tests;

public sealed class WriteToolsTests
{
    [Fact]
    public async Task CreateWorkItem_ReturnsPolicyDenied_WhenConfirmFalse()
    {
        var apiClient = new CapturingApiClient();
        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["proj"]
        });

        var response = await WorkItemTools.CreateWorkItem(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            workItemType: "Task",
            title: "New task",
            confirm: false);

        Assert.False(response.Ok);
        Assert.Equal("policy_denied", response.Errors[0].Code);
    }

    [Fact]
    public async Task CreateWorkItem_ReturnsPolicyDenied_WhenWritesDisabled()
    {
        var apiClient = new CapturingApiClient();
        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = false,
            WriteProjectAllowlist = ["proj"]
        });

        var response = await WorkItemTools.CreateWorkItem(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            workItemType: "Task",
            title: "New task",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("policy_denied", response.Errors[0].Code);
    }

    [Fact]
    public async Task QueuePipelineRun_ReturnsPolicyDenied_WhenProjectNotAllowlisted()
    {
        var apiClient = new CapturingApiClient();
        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["other-project"]
        });

        var response = await PipelineTools.QueuePipelineRun(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            pipelineId: 10,
            branchRef: "refs/heads/main",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("policy_denied", response.Errors[0].Code);
    }

    [Fact]
    public async Task CreateWorkItem_SendsPatch_WhenAllowed()
    {
        var apiClient = new CapturingApiClient
        {
            JsonResponse = new JsonObject
            {
                ["id"] = 123
            }
        };

        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["proj"]
        });

        var response = await WorkItemTools.CreateWorkItem(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            workItemType: "Task",
            title: "New task",
            fields: new Dictionary<string, JsonNode?>
            {
                ["Custom.Foo"] = "Bar"
            },
            relations: new JsonArray
            {
                new JsonObject
                {
                    ["rel"] = "ArtifactLink",
                    ["url"] = "vstfs:///Build/Build/1"
                }
            },
            confirm: true,
            idempotencyKey: "idem-1");

        Assert.True(response.Ok);
        Assert.Equal("PATCH", apiClient.LastMethod);
        Assert.Equal("application/json-patch+json", apiClient.LastContentType);
        Assert.Equal("idem-1", apiClient.LastHeaders?["Idempotency-Key"]);

        var patch = Assert.IsType<JsonArray>(apiClient.LastPatchPayload);
        Assert.Contains(patch, node => node?["path"]?.GetValue<string>() == "/fields/System.Title");
        Assert.Contains(patch, node => node?["path"]?.GetValue<string>() == "/fields/Custom.Foo");
        Assert.Contains(patch, node => node?["path"]?.GetValue<string>() == "/relations/-");
    }

    [Fact]
    public async Task AddPullRequestComment_ReturnsValidationError_WhenThreadContextIsPartial()
    {
        var apiClient = new CapturingApiClient();
        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["proj"]
        });

        var response = await PullRequestTools.AddPullRequestComment(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            repository: "repo",
            pullRequestId: 5,
            comment: "hello",
            filePath: "/src/Program.cs",
            confirm: true);

        Assert.False(response.Ok);
        Assert.Equal("validation_error", response.Errors[0].Code);
    }

    [Fact]
    public async Task QueuePipelineRun_SendsExpectedPayload_WhenAllowed()
    {
        var apiClient = new CapturingApiClient
        {
            JsonResponse = new JsonObject
            {
                ["id"] = 88
            }
        };

        var gate = new WriteSafetyGate(new AzureDevOpsOptions
        {
            Organization = "org",
            Pat = "pat",
            EnableWriteTools = true,
            WriteProjectAllowlist = ["proj"]
        });

        var response = await PipelineTools.QueuePipelineRun(
            apiClient,
            gate,
            NullLoggerFactory.Instance,
            project: "proj",
            pipelineId: 42,
            branchRef: "refs/heads/main",
            variables: new Dictionary<string, string>
            {
                ["BuildReason"] = "manual"
            },
            templateParameters: new Dictionary<string, JsonNode?>
            {
                ["deploy"] = true
            },
            confirm: true,
            idempotencyKey: "idem-2");

        Assert.True(response.Ok);
        Assert.Equal("POST", apiClient.LastMethod);
        Assert.Equal("idem-2", apiClient.LastHeaders?["Idempotency-Key"]);

        var payload = Assert.IsType<JsonObject>(apiClient.LastPostPayload);
        Assert.Equal("refs/heads/main", payload["resources"]?["repositories"]?["self"]?["refName"]?.GetValue<string>());
        Assert.Equal("manual", payload["variables"]?["BuildReason"]?["value"]?.GetValue<string>());
        Assert.True(payload["templateParameters"]?["deploy"]?.GetValue<bool>());
    }

    private sealed class CapturingApiClient : IAzureDevOpsApiClient
    {
        public JsonNode? JsonResponse { get; set; } = new JsonObject();

        public string? LastMethod { get; private set; }

        public string? LastContentType { get; private set; }

        public JsonNode? LastPostPayload { get; private set; }

        public JsonNode? LastPatchPayload { get; private set; }

        public IReadOnlyDictionary<string, string>? LastHeaders { get; private set; }

        public Task<AzureDevOpsApiResponse<JsonNode?>> GetJsonAsync(
            string requestUri,
            string? requestId = null,
            CancellationToken cancellationToken = default)
        {
            LastMethod = "GET";
            return BuildResponse(requestId);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PostJsonAsync(
            string requestUri,
            object payload,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            LastMethod = "POST";
            LastHeaders = headers;
            LastPostPayload = payload switch
            {
                JsonNode node => node.DeepClone(),
                _ => JsonSerializer.SerializeToNode(payload)
            };

            return BuildResponse(requestId);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> PatchJsonAsync(
            string requestUri,
            JsonNode payload,
            string contentType,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            LastMethod = "PATCH";
            LastHeaders = headers;
            LastContentType = contentType;
            LastPatchPayload = payload.DeepClone();
            return BuildResponse(requestId);
        }

        public Task<AzureDevOpsApiResponse<JsonNode?>> DeleteJsonAsync(
            string requestUri,
            string? requestId = null,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            LastMethod = "DELETE";
            LastHeaders = headers;
            return BuildResponse(requestId);
        }

        private Task<AzureDevOpsApiResponse<JsonNode?>> BuildResponse(string? requestId)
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
