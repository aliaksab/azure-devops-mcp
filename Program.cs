using System.Net.Http.Headers;
using System.Text;
using azure_devops.Configuration;
using azure_devops.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

var builder = Host.CreateEmptyApplicationBuilder(settings: null);

builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

var azdoOptions = AzureDevOpsOptions.FromEnvironment();
azdoOptions.Validate();

builder.Services.AddSingleton(azdoOptions);

builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

builder.Services.AddSingleton(_ =>
{
    var client = new HttpClient
    {
        BaseAddress = new Uri($"https://dev.azure.com/{azdoOptions.Organization}/")
    };

    var patToken = Convert.ToBase64String(Encoding.ASCII.GetBytes($":{azdoOptions.Pat}"));
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", patToken);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("azure-devops-mcp", "2.0"));

    return client;
});

builder.Services.AddSingleton<IAzureDevOpsApiClient, AzureDevOpsApiClient>();
builder.Services.AddSingleton<IWriteSafetyGate, WriteSafetyGate>();

var app = builder.Build();
await app.RunAsync();
