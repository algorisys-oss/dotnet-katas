using System.Net;
using System.Net.Http.Json;
using FluentValidation.TestHelper;
using Microsoft.AspNetCore.Mvc.Testing;
using Solution;
using Xunit;

namespace Tests;

public class ValidatorTests
{
    [Fact]
    public void Valid_input_passes()
    {
        var validator = new RegisterUserValidator();
        var result = validator.Validate(new RegisterUser("alex@example.com", "secret123", 25, "IN"));
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Empty_email_fails_with_required_message()
    {
        var validator = new RegisterUserValidator();
        var result = validator.TestValidate(new RegisterUser("", "secret123", 25, "IN"));
        result.ShouldHaveValidationErrorFor(u => u.Email)
              .WithErrorMessage("email is required");
    }

    [Fact]
    public void Malformed_email_fails_with_format_message()
    {
        var validator = new RegisterUserValidator();
        var result = validator.TestValidate(new RegisterUser("not-an-email", "secret123", 25, "IN"));
        result.ShouldHaveValidationErrorFor(u => u.Email)
              .WithErrorMessage("email format invalid");
    }

    [Fact]
    public void Password_without_digit_fails()
    {
        var validator = new RegisterUserValidator();
        var result = validator.TestValidate(new RegisterUser("a@b.com", "onlyletters", 25, "IN"));
        result.ShouldHaveValidationErrorFor(u => u.Password)
              .WithErrorMessage("password must include a letter and a digit");
    }

    [Fact]
    public void Age_below_minimum_fails()
    {
        var validator = new RegisterUserValidator();
        var result = validator.TestValidate(new RegisterUser("a@b.com", "secret123", 10, "IN"));
        result.ShouldHaveValidationErrorFor(u => u.Age);
    }

    [Fact]
    public void Country_must_be_two_letters_or_null()
    {
        var validator = new RegisterUserValidator();

        validator.TestValidate(new RegisterUser("a@b.com", "secret123", 25, null))
                 .ShouldNotHaveValidationErrorFor(u => u.Country);
        validator.TestValidate(new RegisterUser("a@b.com", "secret123", 25, "IN"))
                 .ShouldNotHaveValidationErrorFor(u => u.Country);
        validator.TestValidate(new RegisterUser("a@b.com", "secret123", 25, "India"))
                 .ShouldHaveValidationErrorFor(u => u.Country);
    }
}

public class EndpointValidationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public EndpointValidationTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Endpoint_returns_400_with_field_errors_on_bad_input()
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/users",
            new RegisterUser("bad", "abc", 5, "India"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();

        // ValidationProblemDetails has an "errors" object keyed by property.
        Assert.Contains("Email", body);
        Assert.Contains("Password", body);
        Assert.Contains("Age", body);
        Assert.Contains("Country", body);
    }

    [Fact]
    public async Task Endpoint_returns_201_on_valid_input()
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/users",
            new RegisterUser("alex@example.com", "secret123", 25, "IN"));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
    }
}
