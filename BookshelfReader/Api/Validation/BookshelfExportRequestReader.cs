using System.Buffers;
using System.Text.Json;
using BookshelfReader.Core.Models;
using BookshelfReader.Core.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace BookshelfReader.Api.Validation;

internal sealed record ExportRequestReadResult(BookshelfExportRequest? Request, ProblemHttpResult? Problem)
{
    public bool IsSuccess => Request is not null && Problem is null;
}

/// <summary>
/// Reads the export endpoint's JSON body within <see cref="ExportOptions.MaxRequestBytes"/>,
/// including chunked requests and hosts without their own limit, then checks it
/// against the configured photo and book counts.
/// </summary>
internal sealed class BookshelfExportRequestReader
{
    internal const int MaxLabelLength = 256;

    private readonly ExportOptions _options;
    private readonly JsonSerializerOptions _serializerOptions;

    public BookshelfExportRequestReader(IOptions<ExportOptions> options, IOptions<JsonOptions> jsonOptions)
    {
        _options = options.Value;
        _serializerOptions = jsonOptions.Value.SerializerOptions;
    }

    public async Task<ExportRequestReadResult> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType())
        {
            return Failure(TypedResults.Problem(
                title: "Unsupported media type",
                detail: "Send the export request as application/json.",
                statusCode: StatusCodes.Status415UnsupportedMediaType));
        }

        long maxBytes = _options.MaxRequestBytes;
        if (request.ContentLength > maxBytes)
        {
            return Failure(TooLarge(maxBytes));
        }

        IHttpMaxRequestBodySizeFeature? sizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }
            && (sizeFeature.MaxRequestBodySize is null || sizeFeature.MaxRequestBodySize > maxBytes))
        {
            sizeFeature.MaxRequestBodySize = maxBytes;
        }

        byte[]? body;
        try
        {
            body = await ReadBoundedAsync(request.Body, maxBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Failure(TooLarge(maxBytes));
        }

        if (body is null)
        {
            return Failure(TooLarge(maxBytes));
        }

        BookshelfExportRequest? exportRequest;
        try
        {
            exportRequest = JsonSerializer.Deserialize<BookshelfExportRequest>(body, _serializerOptions);
        }
        catch (JsonException)
        {
            return Failure(ValidationFailure("body", "The request body must be a JSON object with an 'images' array."));
        }

        ProblemHttpResult? problem = Validate(exportRequest);
        return problem is null ? new ExportRequestReadResult(exportRequest, null) : Failure(problem);
    }

    internal static ProblemHttpResult ValidationFailure(string key, string message)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = new[] { message } };
        return TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
    }

    private ProblemHttpResult? Validate(BookshelfExportRequest? request)
    {
        if (request?.Images is not { Count: > 0 } images)
        {
            return ValidationFailure("images", "At least one photo's results are required.");
        }

        if (images.Count > _options.MaxImages)
        {
            return ValidationFailure("images", $"At most {_options.MaxImages} photos can be exported at once.");
        }

        long bookCount = 0;
        for (int i = 0; i < images.Count; i++)
        {
            BookshelfExportImage? image = images[i];
            if (image?.Books is null)
            {
                return ValidationFailure($"images[{i}].books", "Each photo needs a 'books' array.");
            }

            if (image.Label?.Length > MaxLabelLength)
            {
                return ValidationFailure($"images[{i}].label", $"Photo labels can be at most {MaxLabelLength} characters.");
            }

            if (image.Books.Exists(book => book is null))
            {
                return ValidationFailure($"images[{i}].books", "Book entries cannot be null.");
            }

            bookCount += image.Books.Count;
        }

        return bookCount > _options.MaxBooks
            ? ValidationFailure("images", $"At most {_options.MaxBooks} books can be exported at once.")
            : null;
    }

    private static ProblemHttpResult TooLarge(long maxBytes)
    {
        return TypedResults.Problem(
            title: "Export request too large",
            detail: $"The export request exceeds the configured limit of {maxBytes} bytes.",
            statusCode: StatusCodes.Status413PayloadTooLarge);
    }

    private static ExportRequestReadResult Failure(ProblemHttpResult problem)
    {
        return new ExportRequestReadResult(null, problem);
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new MemoryStream();
        await using (buffer.ConfigureAwait(false))
        {
            byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
            try
            {
                int bytesRead;
                while ((bytesRead = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + bytesRead > maxBytes)
                    {
                        return null;
                    }

                    await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }

            return buffer.ToArray();
        }
    }
}
