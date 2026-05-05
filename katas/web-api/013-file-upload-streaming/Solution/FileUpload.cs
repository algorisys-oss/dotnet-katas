using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Solution;

public sealed record UploadResult(string FileName, long ByteCount, string Sha256Prefix);

public static class FileUpload
{
    // BAD — buffers the whole file in memory before processing.
    // For 1 GB upload, allocates 1 GB of heap (and may OOM).
    public static async Task<UploadResult> ReadAllToMemoryAsync(
        IFormFile file, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        return new UploadResult(
            file.FileName,
            bytes.Length,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Substring(0, 8));
    }

    // GOOD — process the stream in chunks; bounded memory.
    public static async Task<UploadResult> StreamThroughHasherAsync(
        Stream stream, string fileName, CancellationToken ct)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var buffer = new byte[81920];          // typical streaming buffer
        long total = 0;

        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            sha.TransformBlock(buffer, 0, read, null, 0);
            total += read;
        }
        sha.TransformFinalBlock([], 0, 0);

        return new UploadResult(
            fileName,
            total,
            Convert.ToHexString(sha.Hash!).Substring(0, 8));
    }

    // STREAMING multipart — read sections one at a time without buffering the whole body.
    // Right for unknown number of files / mixed parts.
    public static async Task<UploadResult> ProcessMultipartAsync(
        Stream requestBody, string contentType, CancellationToken ct)
    {
        var boundary = MultipartRequestHelper.GetBoundary(MediaTypeHeaderValue.Parse(contentType), 70);
        var reader = new MultipartReader(boundary, requestBody);

        var section = await reader.ReadNextSectionAsync(ct);
        while (section is not null)
        {
            if (ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                && MultipartRequestHelper.HasFileContentDisposition(disposition))
            {
                var fileName = disposition.FileName.Value ?? disposition.FileNameStar.Value ?? "(unnamed)";
                return await StreamThroughHasherAsync(section.Body, fileName, ct);
            }
            section = await reader.ReadNextSectionAsync(ct);
        }
        throw new InvalidOperationException("No file section found");
    }
}

internal static class MultipartRequestHelper
{
    public static string GetBoundary(MediaTypeHeaderValue contentType, int lengthLimit)
    {
        var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary))
            throw new InvalidDataException("Missing content-type boundary.");
        if (boundary.Length > lengthLimit)
            throw new InvalidDataException($"Multipart boundary length exceeds {lengthLimit}.");
        return boundary;
    }

    public static bool HasFileContentDisposition(ContentDispositionHeaderValue disposition) =>
        disposition is not null
        && disposition.DispositionType.Equals("form-data")
        && (!string.IsNullOrEmpty(disposition.FileName.Value)
            || !string.IsNullOrEmpty(disposition.FileNameStar.Value));
}
