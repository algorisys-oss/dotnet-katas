---
id: web-api/013-file-upload-streaming
title: "Stream a large file upload without OOMing: multipart, chunks, bounded memory"
topic: web-api
subtopic: streaming
difficulty: mid
companies: []
tags: [file-upload, stream, multipart, memory, performance]
estimated_minutes: 22
---

## Problem

Mid-Senior interview prompt:

> "An API endpoint that uploads a file is taking too long and consuming too much memory. How do you refactor it using streams?"

The naive code that ships in week one:

```csharp
[HttpPost("upload")]
public async Task<IActionResult> Upload(IFormFile file)
{
    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);          // ← loads the whole file into memory
    var bytes = ms.ToArray();
    var hash = SHA256.HashData(bytes);
    SaveSomewhere(bytes);
    return Ok(new { Size = bytes.Length });
}
```

Works for 1 MB CSVs. Falls over on 1 GB videos. Refactor it to bounded memory.

## Clarifying Questions

- Maximum file size we expect / want to accept?
- Single file per request, or multipart with multiple parts?
- Do we need to scan / hash / transform the bytes, or just persist?
- Where does it land: local disk, S3, Azure Blob? Affects whether we can stream end-to-end.
- Are uploads authenticated / rate-limited?

## Solution

```csharp
public static async Task<UploadResult> StreamThroughHasherAsync(
    Stream stream, string fileName, CancellationToken ct)
{
    using var sha = SHA256.Create();
    var buffer = new byte[81920];   // 80 KB: fits inside L1/L2 cache
    long total = 0;

    int read;
    while ((read = await stream.ReadAsync(buffer, ct)) > 0)
    {
        sha.TransformBlock(buffer, 0, read, null, 0);
        total += read;
    }
    sha.TransformFinalBlock([], 0, 0);

    return new UploadResult(fileName, total, Convert.ToHexString(sha.Hash!).Substring(0, 8));
}
```

For multipart bodies (files plus fields):

```csharp
var boundary = MultipartRequestHelper.GetBoundary(...);
var reader = new MultipartReader(boundary, requestBody);
var section = await reader.ReadNextSectionAsync(ct);
while (section is not null)
{
    if (HasFileContentDisposition(section)) { return await StreamHash(section.Body, ...); }
    section = await reader.ReadNextSectionAsync(ct);
}
```

## Walkthrough

### Why `IFormFile` + `MemoryStream` is the wrong shape

When ASP.NET Core sees a multipart upload, by default it **buffers the entire body** before invoking the controller. `IFormFile` is convenient (`file.OpenReadStream()`, `file.CopyToAsync(...)`), but the framework has already done the buffering. For a 500 MB file, that buffering allocates ≥ 500 MB before your code runs.

Two settings knobs:

```csharp
// Per-endpoint (Program.cs):
builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 100 * 1024 * 1024;   // hard cap
    o.MemoryBufferThreshold = 1 * 1024 * 1024;        // spill to disk after 1 MB
});

// Server-level (Kestrel):
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1L * 1024 * 1024 * 1024);
```

`MemoryBufferThreshold` matters: the framework buffers the body up to this size in memory, then spills the rest to a temp file. Setting it small (1 MB) prevents the OOM but adds disk I/O overhead. Setting it large keeps things in memory.

### The streaming alternative: bypass `IFormFile`

For genuinely large uploads, disable model binding and read the request body directly:

```csharp
[HttpPost("upload")]
[DisableFormValueModelBinding]
[RequestSizeLimit(1L * 1024 * 1024 * 1024)]   // 1 GB
public async Task<IActionResult> Upload()
{
    var contentType = Request.ContentType ?? throw new ArgumentException("missing content-type");
    var result = await FileUpload.ProcessMultipartAsync(Request.Body, contentType, HttpContext.RequestAborted);
    return Ok(result);
}
```

Inside `ProcessMultipartAsync`:

1. **Parse the multipart boundary** from the `Content-Type` header.
2. **Iterate sections** with `MultipartReader.ReadNextSectionAsync`.
3. **Stream each section's body** into your processing pipeline (hash, transcode, S3 upload).

Each section's `section.Body` is a stream that reads from the request socket as needed. You never see the whole file: bytes flow through your processing in 80 KB chunks.

### Why 80 KB

The "magic" buffer size of 81920 (80 KB) appears in many BCL streams (`Stream.CopyTo`, `BufferedStream`). It's chosen because:

- Below 85 KB → does not land on the Large Object Heap.
- Big enough to amortise per-call syscall overhead.
- Fits in modern CPU L2 caches alongside other working data.

Smaller (e.g., 4 KB) means more iterations, more syscalls. Larger (e.g., 1 MB) lands on LOH and stays there until gen-2 GC.

### Streaming + downstream upload (S3, Blob)

The full pipe-through pattern:

```csharp
await using var s3Stream = await s3Client.UploadStreamAsync(key, multipartSection.Body, ct);
```

Many SDKs accept a `Stream` as input and read it as the upload progresses. The data flows: client socket → ASP.NET → multipart reader → S3 client → HTTP socket to S3, never materialising in your process's heap.

The result: serve 1 GB uploads with 100 MB process memory.

### Validation, not buffering

You usually want to *check* something about the file (extension, magic bytes, virus scan). Patterns:

- **Magic bytes.** Read the first 32 bytes into a small `Span<byte>`, validate, then stream the rest.
- **Size cap.** Track bytes read, abort if exceeded (don't trust `Content-Length` alone; clients can lie).
- **Virus scanning.** Most scanners accept a stream.

Do these on the streaming path, not by buffering first.

### `[DisableRequestSizeLimit]` is the wrong default

Some tutorials disable size limits to "make uploads work". Don't. Set explicit, generous-but-finite limits. An attacker uploading TBs to your endpoint will DoS the server.

```csharp
// WRONG
[DisableRequestSizeLimit]
public async Task<IActionResult> Upload() { ... }

// RIGHT
[RequestSizeLimit(100L * 1024 * 1024)]
public async Task<IActionResult> Upload() { ... }
```

### Backpressure

Streaming naturally provides backpressure: if your downstream (S3, DB) is slow, the read from the client socket pauses. The TCP receive window fills, the client throttles. No buffering = automatic backpressure.

The naive `IFormFile` + `MemoryStream` pattern eliminates backpressure; you accept bytes as fast as the client sends them and only push downstream after you have it all. Slow downstream = swelling memory.

### `IFormFile` is fine for small files

Don't refactor every upload endpoint. For files reliably < 5 MB (avatars, small CSVs, profile docs), `IFormFile` is the simplest, most testable path. Use streaming when:

- File size can exceed ~10 MB.
- Throughput matters (high concurrency).
- Memory budget is tight (containers, serverless).

## Tradeoffs

The refactor's payoff is that memory stops scaling with file size. Buffering makes peak memory a function of what the client sent, so a 500 MB upload costs 500 MB before your handler runs and ten concurrent ones cost 5 GB. Streaming through an 80 KB buffer makes peak memory a function of concurrency alone, so 1 GB uploads run inside a 100 MB process. That buffer size needs no tuning: under 85 KB keeps it off the Large Object Heap, and it is large enough to amortise the syscall per read. A 1 MB buffer puts an LOH allocation in the hot path of every upload; a 4 KB one multiplies syscalls by twenty.

You pay for it in the model binding you give up. `[DisableFormValueModelBinding]` means no `IFormFile`, no bound form fields, and manual iteration over multipart sections to find the file and read the other values yourself. That is real code for an avatar upload capped at 2 MB. Below roughly 10 MB, `IFormFile` is simpler, more testable, and correct. Streaming is for endpoints where size can grow, concurrency is high, or the memory budget is a container limit.

Backpressure is the benefit that never shows up in a memory graph. Streaming couples your read rate to your downstream write rate, so a slow S3 pauses the socket read, the TCP window fills, and the client throttles itself. Buffering severs that link: you take bytes as fast as they arrive and only learn the downstream is slow once the whole file is already in hand, with the memory already spent.

`MemoryBufferThreshold` is the middle setting worth knowing, because it trades memory for disk rather than fixing anything. Set it to 1 MB and the framework spills past that to a temp file, so the OOM goes away and you buy disk I/O plus temp-file cleanup on every large upload. It is the cheap option when restructuring the endpoint is not on the table.

Size limits are not a tradeoff, and `[DisableRequestSizeLimit]` solves nothing. Streaming makes an unbounded upload survivable in memory and does nothing about the bandwidth, the disk, or the time a worker spends on it. Cap the request, count bytes as you read them rather than trusting `Content-Length`, and abort when the count passes the cap.

## Alternatives

1. **Direct-to-storage upload** (presigned URLs): client uploads to S3 / Azure Blob directly with a one-time URL your API issues. The API never touches the bytes. Best at scale.
2. **Tus.io resumable upload protocol.** For large files where retry-on-failure matters.
3. **Chunked upload API.** Client splits and uploads chunks; server reassembles. Adds complexity but lets you resume.
4. **Background upload.** Accept fast (write to a queue), process async. Decouples the request lifetime from upload duration.

## Follow-up Questions

- The user uploads a 2 GB file but the connection drops at 1 GB. What state is your server in?
- For 100 concurrent 100 MB uploads, what's the memory footprint with streaming vs `IFormFile`?
- A presigned-URL pattern bypasses your API for the upload. How do you do virus scanning?
- Why does `MemoryBufferThreshold` default to 64 KB? When would you raise it?
- What's the difference between `Stream.ReadAsync` and `Stream.CopyToAsync` for large data?

## Common Mistakes

- `MemoryStream` to buffer the upload: OOM on large files.
- `[DisableRequestSizeLimit]`: accepts arbitrary-size uploads; DoS surface.
- Reading `Request.Form["file"]` then `OpenReadStream`: model binding already buffered. Use `[DisableFormValueModelBinding]` and parse multipart manually.
- Tiny buffer (`new byte[1024]`): many syscalls, slow throughput.
- Huge buffer (`new byte[10*1024*1024]`): LOH allocation, gen-2 pressure.
- Forgetting `RequestAborted`: disconnection by client doesn't stop the server work.
