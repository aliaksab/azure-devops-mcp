using System.Text.Json.Nodes;
using azure_devops.Configuration;
using azure_devops.Contracts;
using azure_devops.Services;

namespace azure_devops.Tools;

internal static class ToolResponses
{
    public static ToolResponse<JsonNode?> Success(
        string summary,
        JsonNode? data,
        string requestId,
        PagingMeta? paging = null)
    {
        return new ToolResponse<JsonNode?>
        {
            Ok = true,
            Summary = summary,
            Data = data,
            Errors = [],
            Meta = new ToolMeta
            {
                RequestId = requestId,
                ApiVersion = AzureDevOpsOptions.ApiVersion,
                Paging = paging
            }
        };
    }

    public static ToolResponse<JsonNode?> ValidationError(string message, string requestId)
    {
        return Error(
            code: "validation_error",
            message: message,
            requestId: requestId,
            details: null);
    }

    public static ToolResponse<JsonNode?> Error(
        string code,
        string message,
        string requestId,
        object? details)
    {
        return ErrorWithData(
            code: code,
            message: message,
            requestId: requestId,
            details: details,
            data: null);
    }

    public static ToolResponse<JsonNode?> ErrorWithData(
        string code,
        string message,
        string requestId,
        object? details,
        JsonNode? data)
    {
        return new ToolResponse<JsonNode?>
        {
            Ok = false,
            Summary = message,
            Data = data,
            Errors =
            [
                new ToolError
                {
                    Code = code,
                    Message = message,
                    Details = details
                }
            ],
            Meta = new ToolMeta
            {
                RequestId = requestId,
                ApiVersion = AzureDevOpsOptions.ApiVersion
            }
        };
    }

    public static ToolResponse<JsonNode?> FromApiException(AzureDevOpsApiException exception)
    {
        return Error(
            code: exception.Code,
            message: exception.Message,
            requestId: exception.RequestId,
            details: new
            {
                statusCode = exception.StatusCode,
                retryAfter = exception.RetryAfter,
                responseBody = exception.ResponseBody
            });
    }
}
