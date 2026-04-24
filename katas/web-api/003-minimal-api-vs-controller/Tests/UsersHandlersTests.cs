using Microsoft.AspNetCore.Http.HttpResults;
using Solution;
using Xunit;

namespace Tests;

public class UsersHandlersTests
{
    [Fact]
    public async Task Get_missing_returns_NotFound()
    {
        var svc = new InMemoryUserService();
        var result = await UsersHandlers.GetById(99, svc);
        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task Create_then_get_returns_Ok_with_user()
    {
        var svc = new InMemoryUserService();
        var created = await UsersHandlers.Create(new CreateUserDto("Ada"), svc);
        Assert.IsType<Created<UserDto>>(created.Result);

        var got = await UsersHandlers.GetById(1, svc);
        var ok = Assert.IsType<Ok<UserDto>>(got.Result);
        Assert.Equal("Ada", ok.Value!.Name);
    }

    [Fact]
    public async Task Create_with_empty_name_returns_BadRequest()
    {
        var svc = new InMemoryUserService();
        var result = await UsersHandlers.Create(new CreateUserDto(""), svc);
        Assert.IsType<BadRequest<string>>(result.Result);
    }
}
