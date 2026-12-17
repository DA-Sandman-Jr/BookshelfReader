using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BookshelfReader.Api.Extensions;
using BookshelfReader.Core.Abstractions;
using BookshelfReader.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BookshelfReader.Tests.Integration;

public class BookshelfExportApiTests
{
    private const string ApiKey = "export-test-key";
    private const string ExportPath = "/api/bookshelf/export";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Export_Csv_ReturnsAttachmentWithOneRowPerBook()
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", SessionPayload(), app);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("bookshelf-books.csv", response.Content.Headers.ContentDisposition.FileNameStar);
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"), StringComparer.Ordinal);
        Assert.Contains("no-store", response.Headers.GetValues("Cache-Control"), StringComparer.Ordinal);

        string body = await response.Content.ReadAsStringAsync(app.Lifetime.ApplicationStopping);
        string[] lines = body.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("kitchen.jpg,1,Dune,", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("kitchen.jpg,2,Emma,", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("Photo 2,1,Beloved,", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_Xlsx_ReturnsWorkbookAttachment()
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "XLSX", SessionPayload(), app);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(BookshelfExportFile.XlsxContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("bookshelf-books.xlsx", response.Content.Headers.ContentDisposition!.FileNameStar);
        byte[] content = await response.Content.ReadAsByteArrayAsync(app.Lifetime.ApplicationStopping);
        Assert.Equal("PK"u8.ToArray(), content.Take(2));
    }

    [Fact]
    public async Task Export_AcceptsParseResultsSentBackUnchanged()
    {
        var parseResult = new ParseResult
        {
            ImageId = Guid.NewGuid(),
            Books = { new BookCandidate { Title = "Dune", Author = "Frank Herbert", Confidence = 0.9, Genres = { "Science Fiction" } } },
            Diagnostics = new Diagnostics { SegmentCount = 1, ElapsedMs = 12, Notes = { "note" } }
        };
        string parseJson = JsonSerializer.Serialize(parseResult, WebJson);
        string payload = $"{{\"images\":[{parseJson}]}}";

        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await PostJsonAsync(client, "csv", payload, app);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(app.Lifetime.ApplicationStopping);
        Assert.Contains("Photo 1,1,Dune,Frank Herbert,No,90,", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pdf")]
    [InlineData("1")]
    public async Task Export_WithMissingOrUnknownFormat_ReturnsValidationProblem(string? format)
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, format, SessionPayload(), app);

        await AssertValidationProblemAsync(response, "format", app);
    }

    [Fact]
    public async Task Export_WithNonJsonBody_ReturnsUnsupportedMediaType()
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();
        using var content = new StringContent(SessionPayload(), Encoding.UTF8, "text/plain");

        using HttpResponseMessage response = await client.PostAsync($"{ExportPath}?format=csv", content, app.Lifetime.ApplicationStopping);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Export_WhenBodyExceedsLimit_RejectsKnownAndUnknownLengths(bool unknownLength)
    {
        await using WebApplication app = await CreateAppAsync(("Export:MaxRequestBytes", "1024"));
        using HttpClient client = app.GetTestClient();
        string payload = $"{{\"images\":[{{\"label\":\"{new string('x', 2000)}\",\"books\":[]}}]}}";
        using var json = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpContent content = unknownLength ? new UnknownLengthContent(json) : json;

        using HttpResponseMessage response = await client.PostAsync($"{ExportPath}?format=csv", content, app.Lifetime.ApplicationStopping);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("{\"images\":[", "body")]
    [InlineData("null", "images")]
    [InlineData("{}", "images")]
    [InlineData("{\"images\":[]}", "images")]
    [InlineData("{\"images\":[null]}", "images[0].books")]
    [InlineData("{\"images\":[{\"books\":null}]}", "images[0].books")]
    [InlineData("{\"images\":[{\"books\":[null]}]}", "images[0].books")]
    public async Task Export_WithMalformedRequest_ReturnsValidationProblem(string payload, string errorKey)
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", payload, app);

        await AssertValidationProblemAsync(response, errorKey, app);
    }

    [Fact]
    public async Task Export_WithOverlongLabel_ReturnsValidationProblem()
    {
        await using WebApplication app = await CreateAppAsync();
        using HttpClient client = app.GetTestClient();
        string payload = $"{{\"images\":[{{\"label\":\"{new string('x', 257)}\",\"books\":[]}}]}}";

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", payload, app);

        await AssertValidationProblemAsync(response, "images[0].label", app);
    }

    [Fact]
    public async Task Export_WithMorePhotosThanConfigured_ReturnsValidationProblem()
    {
        await using WebApplication app = await CreateAppAsync(("Export:MaxImages", "1"));
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", SessionPayload(), app);

        await AssertValidationProblemAsync(response, "images", app);
    }

    [Fact]
    public async Task Export_WithMoreBooksThanConfigured_ReturnsValidationProblem()
    {
        await using WebApplication app = await CreateAppAsync(("Export:MaxBooks", "2"));
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", SessionPayload(), app);

        await AssertValidationProblemAsync(response, "images", app);
    }

    [Fact]
    public async Task Export_WhenApiKeyRequired_RejectsMissingKeyAndAcceptsValidKey()
    {
        await using WebApplication app = await CreateAppAsync(("Authentication:ApiKey:RequireApiKey", "true"));
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage anonymous = await PostJsonAsync(client, "csv", SessionPayload(), app);
        using HttpResponseMessage authorized = await PostJsonAsync(client, "csv", SessionPayload(), app, ApiKey);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
    }

    [Fact]
    public async Task Export_IsNotThrottledByTheParseRateLimit()
    {
        await using WebApplication app = await CreateAppAsync(
            ("RateLimiting:Parse:Enabled", "true"),
            ("RateLimiting:Parse:PermitLimit", "1"));
        using HttpClient client = app.GetTestClient();

        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage response = await PostJsonAsync(client, "csv", SessionPayload(), app);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Export_WhenDisabled_IsNotMapped()
    {
        await using WebApplication app = await CreateAppAsync(("Export:Enabled", "false"));
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await PostJsonAsync(client, "csv", SessionPayload(), app);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string SessionPayload()
    {
        var request = new BookshelfExportRequest
        {
            Images =
            {
                new BookshelfExportImage
                {
                    Label = "kitchen.jpg",
                    Books = { new BookCandidate { Title = "Dune" }, new BookCandidate { Title = "Emma" } }
                },
                new BookshelfExportImage { Books = { new BookCandidate { Title = "Beloved" } } }
            }
        };
        return JsonSerializer.Serialize(request, WebJson);
    }

    private static async Task<HttpResponseMessage> PostJsonAsync(
        HttpClient client,
        string? format,
        string payload,
        WebApplication app,
        string? apiKey = null)
    {
        string path = format is null ? ExportPath : $"{ExportPath}?format={Uri.EscapeDataString(format)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        if (apiKey is not null)
        {
            request.Headers.Add("X-API-Key", apiKey);
        }

        return await client.SendAsync(request, app.Lifetime.ApplicationStopping);
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, string errorKey, WebApplication app)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(app.Lifetime.ApplicationStopping));
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(errorKey, out _), $"Expected an error for '{errorKey}'.");
    }

    private static async Task<WebApplication> CreateAppAsync(params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ClaudeVision:ApiKey"] = "test-key",
            ["Authentication:ApiKey:RequireApiKey"] = "false",
            ["Authentication:ApiKey:ValidKeys:0"] = ApiKey,
            ["Enrichment:Enabled"] = "false"
        };
        foreach ((string Key, string Value) setting in overrides)
        {
            settings[setting.Key] = setting.Value;
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddBookshelfReaderHost();
        builder.Services.Replace(ServiceDescriptor.Singleton<IVisionBookReader>(new StubVisionBookReader()));
        WebApplication app = builder.Build();
        app.UseBookshelfReaderHost();
        await app.StartAsync(app.Lifetime.ApplicationStopping);
        // Requests use HTTPS so the host's HTTPS redirection doesn't mask the endpoint.
        app.GetTestServer().BaseAddress = new Uri("https://localhost");
        return app;
    }

    private sealed class StubVisionBookReader : IVisionBookReader
    {
        public Task<VisionReadResult> ReadAsync(byte[] imageData, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new VisionReadResult());
        }
    }

    private sealed class UnknownLengthContent : HttpContent
    {
        private readonly HttpContent _content;

        public UnknownLengthContent(HttpContent content)
        {
            _content = content;
            Headers.ContentType = content.Headers.ContentType;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return _content.CopyToAsync(stream);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
