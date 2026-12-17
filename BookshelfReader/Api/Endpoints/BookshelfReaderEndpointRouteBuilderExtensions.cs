using BookshelfReader.Api.RateLimiting;
using BookshelfReader.Api.Validation;
using BookshelfReader.Core.Abstractions;
using BookshelfReader.Core.Models;
using BookshelfReader.Core.Options;
using BookshelfReader.Extensions.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookshelfReader.Api.Endpoints;

public static partial class BookshelfReaderEndpointRouteBuilderExtensions
{
    private const string ApiBasePath = "/api";
    private const string BooksTag = "Books";
    private const string BookshelfTag = "Bookshelf";

    public static RouteGroupBuilder MapBookshelfReaderApi(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder apiGroup = app.MapGroup(ApiBasePath);

        apiGroup.MapGet("/books/lookup", LookupAsync)
            .WithName("LookupBooks")
            .WithTags(BooksTag)
            .Produces<IEnumerable<BookMetadata>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesValidationProblem();

        ApiKeyAuthenticationOptions apiKeyOptions = app.ServiceProvider.GetRequiredService<IOptions<ApiKeyAuthenticationOptions>>().Value;

        RouteHandlerBuilder parseEndpoint = apiGroup.MapPost("/bookshelf/parse", ParseAsync)
            .WithFormOptions(valueCountLimit: 1, valueLengthLimit: 1024)
            .Accepts<IFormFile>("multipart/form-data")
            .WithName("ParseBookshelf")
            .WithTags(BookshelfTag)
            .Produces<ParseResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesValidationProblem();

        RequireApiKeyIfConfigured(parseEndpoint, apiKeyOptions);

        ParseRateLimitOptions rateLimitOptions = app.ServiceProvider
            .GetRequiredService<IOptions<ParseRateLimitOptions>>().Value;
        if (rateLimitOptions.Enabled)
        {
            parseEndpoint
                .RequireRateLimiting(BookshelfReaderRateLimitingExtensions.ParsePolicyName)
                .Produces(StatusCodes.Status429TooManyRequests);
        }

        ExportOptions exportOptions = app.ServiceProvider.GetRequiredService<IOptions<ExportOptions>>().Value;
        if (exportOptions.Enabled)
        {
            // The export formats results the caller already holds, so it shares
            // the parse endpoint's credential but not its rate limit: a visitor
            // downloading after each photo must not use up their parse budget.
            RouteHandlerBuilder exportEndpoint = apiGroup.MapPost("/bookshelf/export", ExportAsync)
                .Accepts<BookshelfExportRequest>("application/json")
                .WithName("ExportBookshelf")
                .WithTags(BookshelfTag)
                .Produces(StatusCodes.Status200OK, responseType: null,
                    BookshelfExportFile.XlsxContentType, BookshelfExportFile.CsvContentType)
                .Produces(StatusCodes.Status401Unauthorized)
                .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
                .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
                .ProducesValidationProblem();

            RequireApiKeyIfConfigured(exportEndpoint, apiKeyOptions);
        }

        return apiGroup;
    }

    private static void RequireApiKeyIfConfigured(RouteHandlerBuilder endpoint, ApiKeyAuthenticationOptions apiKeyOptions)
    {
        if (apiKeyOptions.RequireApiKey)
        {
            endpoint.RequireAuthorization(new AuthorizeAttribute
            {
                AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme
            });
        }
    }

    private static async Task<Results<Ok<IEnumerable<BookMetadata>>, ProblemHttpResult, ValidationProblem>> LookupAsync(
        string name,
        IBookLookupService lookupService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return CreateValidationProblem("name", "Query 'name' is required.");
        }

        BookLookupResult result = await lookupService.LookupAsync(name, cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return TypedResults.Problem(
                title: "Book lookup failed",
                detail: result.ErrorMessage,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return TypedResults.Ok(result.Books);
    }

    private static async Task<Results<Ok<ParseResult>, ValidationProblem, ProblemHttpResult>> ParseAsync(
        HttpRequest request,
        IBookshelfProcessingService processor,
        IImageUploadRequestHandler uploadRequestHandler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        UploadProcessingResult preparationResult = await uploadRequestHandler.PrepareAsync(request, cancellationToken)
            .ConfigureAwait(false);

        if (!preparationResult.IsSuccess)
        {
            return preparationResult.Problem!;
        }

        await using Stream imageStream = preparationResult.Upload!.Stream;

        try
        {
            ParseResult result = await processor.ProcessAsync(imageStream, cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok(result);
        }
        catch (VisionBookReaderException ex)
        {
            LogVisionFailure(loggerFactory.CreateLogger("BookshelfReader.Api"), ex);
            return TypedResults.Problem(
                title: "Vision service unavailable",
                detail: "The vision service could not process the image. Please try again later.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (InvalidOperationException)
        {
            return CreateValidationProblem("image", "Unable to decode or process the uploaded image.");
        }
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportAsync(
        HttpRequest request,
        string? format,
        BookshelfExportRequestReader requestReader,
        IBookshelfExporter exporter,
        CancellationToken cancellationToken)
    {
        if (!TryParseExportFormat(format, out BookshelfExportFormat exportFormat))
        {
            return BookshelfExportRequestReader.ValidationFailure("format", "Query 'format' must be 'csv' or 'xlsx'.");
        }

        ExportRequestReadResult readResult = await requestReader.ReadAsync(request, cancellationToken).ConfigureAwait(false);
        if (!readResult.IsSuccess)
        {
            return readResult.Problem!;
        }

        BookshelfExportFile file = exporter.Export(readResult.Request!, exportFormat);
        return TypedResults.File(file.Content, file.ContentType, $"bookshelf-books.{file.FileExtension}");
    }

    private static bool TryParseExportFormat(string? format, out BookshelfExportFormat exportFormat)
    {
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            exportFormat = BookshelfExportFormat.Csv;
            return true;
        }

        exportFormat = BookshelfExportFormat.Xlsx;
        return string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The vision provider could not process the image.")]
    private static partial void LogVisionFailure(ILogger logger, Exception exception);

    private static ValidationProblem CreateValidationProblem(string key, string message)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = new[] { message } };
        return TypedResults.ValidationProblem(errors);
    }
}
