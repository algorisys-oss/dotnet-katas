using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Solution;

/// <summary>A book in the catalogue.</summary>
public sealed record Book(int Id, string Title, string Author, decimal Price);

/// <summary>Body for creating a new book.</summary>
public sealed record CreateBook(string Title, string Author, decimal Price);

public static class ApiEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var books = app.MapGroup("/books")
            .WithTags("Books");

        books.MapGet("/", () => Results.Ok(new[]
        {
            new Book(1, "Clean Code", "Robert C. Martin", 1500m),
            new Book(2, "Pragmatic Programmer", "Hunt + Thomas", 1700m)
        }))
        .WithName("ListBooks")
        .WithSummary("Lists all books in the catalogue")
        .WithDescription("Returns the full book catalogue. Pagination is not implemented in this kata.")
        .Produces<Book[]>(StatusCodes.Status200OK);

        books.MapGet("/{id:int}", (int id) =>
            id is 1 or 2
                ? Results.Ok(new Book(id, $"Book {id}", "Author", 1500m))
                : Results.NotFound())
        .WithName("GetBook")
        .WithSummary("Retrieves a single book by id")
        .Produces<Book>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        books.MapPost("/", ([FromBody] CreateBook dto) =>
            string.IsNullOrWhiteSpace(dto.Title)
                ? Results.ValidationProblem(new Dictionary<string, string[]>
                  {
                      ["title"] = new[] { "title is required" }
                  })
                : Results.Created($"/books/{42}", new Book(42, dto.Title, dto.Author, dto.Price)))
        .WithName("CreateBook")
        .WithSummary("Creates a new book in the catalogue")
        .Accepts<CreateBook>("application/json")
        .Produces<Book>(StatusCodes.Status201Created)
        .ProducesValidationProblem();

        // Deprecated endpoint — UI marks it as deprecated.
        books.MapGet("/legacy", () => Results.Ok(new { message = "use /books instead" }))
            .WithName("LegacyList")
            .WithSummary("Old book listing endpoint (deprecated)")
            .WithDescription("Migrate clients to GET /books. This endpoint will be removed in v2.")
            .WithMetadata(new Microsoft.AspNetCore.Http.EndpointDescriptionAttribute("[Deprecated]"))
            .Produces<object>(StatusCodes.Status200OK);
    }
}
