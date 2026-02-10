namespace azure_devops.Services;

public sealed class AzureDevOpsApiException : Exception
{
    public AzureDevOpsApiException(
        string code,
        string message,
        string requestId,
        int? statusCode = null,
        string? retryAfter = null,
        string? responseBody = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
        ResponseBody = responseBody;
        RequestId = requestId;
    }

    public string Code { get; }

    public int? StatusCode { get; }

    public string? RetryAfter { get; }

    public string? ResponseBody { get; }

    public string RequestId { get; }
}
