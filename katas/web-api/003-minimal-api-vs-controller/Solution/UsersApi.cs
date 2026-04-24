using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Solution;

public sealed record UserDto(int Id, string Name);
public sealed record CreateUserDto(string Name);

public interface IUserService
{
    Task<UserDto?> GetAsync(int id);
    Task<UserDto> CreateAsync(CreateUserDto dto);
}

public sealed class InMemoryUserService : IUserService
{
    private readonly Dictionary<int, UserDto> _users = new();
    private int _next = 1;

    public Task<UserDto?> GetAsync(int id) =>
        Task.FromResult(_users.GetValueOrDefault(id));

    public Task<UserDto> CreateAsync(CreateUserDto dto)
    {
        var u = new UserDto(_next++, dto.Name);
        _users[u.Id] = u;
        return Task.FromResult(u);
    }
}

// Handlers exposed as static methods so they are trivially unit-testable.
public static class UsersHandlers
{
    public static async Task<Results<Ok<UserDto>, NotFound>> GetById(int id, IUserService svc)
        => await svc.GetAsync(id) is { } user
            ? TypedResults.Ok(user)
            : TypedResults.NotFound();

    public static async Task<Results<Created<UserDto>, BadRequest<string>>> Create(
        CreateUserDto dto, IUserService svc)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return TypedResults.BadRequest("name required");
        var u = await svc.CreateAsync(dto);
        return TypedResults.Created($"/users/{u.Id}", u);
    }
}
