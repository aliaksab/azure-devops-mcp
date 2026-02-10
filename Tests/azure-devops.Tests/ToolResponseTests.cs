using System.Text.Json.Nodes;
using azure_devops.Contracts;

namespace azure_devops.Tests;

public sealed class ToolResponseTests
{
    [Fact]
    public void ToolResponse_UsesExpectedEnvelopeShape()
    {
        var response = new ToolResponse<JsonNode?>
        {
            Ok = true,
            Summary = "ok",
            Data = new JsonObject
            {
                ["value"] = 1
            },
            Meta = new ToolMeta
            {
                RequestId = "req-1",
                ApiVersion = "7.1",
                Paging = new PagingMeta
                {
                    Top = 50,
                    ContinuationToken = null,
                    HasMore = false
                }
            }
        };

        Assert.True(response.Ok);
        Assert.Equal("ok", response.Summary);
        Assert.Equal("req-1", response.Meta.RequestId);
        Assert.Equal("7.1", response.Meta.ApiVersion);
        Assert.NotNull(response.Meta.Paging);
        Assert.Equal(50, response.Meta.Paging!.Top);
    }
}
