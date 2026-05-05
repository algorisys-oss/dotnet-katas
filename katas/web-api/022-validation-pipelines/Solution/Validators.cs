using FluentValidation;

namespace Solution;

public sealed record RegisterUser(string Email, string Password, int Age, string? Country);

// FluentValidation — declarative, composable, easy to test.
public class RegisterUserValidator : AbstractValidator<RegisterUser>
{
    public RegisterUserValidator()
    {
        RuleFor(u => u.Email)
            .NotEmpty().WithMessage("email is required")
            .EmailAddress().WithMessage("email format invalid");

        RuleFor(u => u.Password)
            .NotEmpty().WithMessage("password is required")
            .MinimumLength(8).WithMessage("password must be at least 8 characters")
            .Must(HaveLetterAndDigit).WithMessage("password must include a letter and a digit");

        RuleFor(u => u.Age)
            .GreaterThanOrEqualTo(13).WithMessage("must be at least 13 years old")
            .LessThanOrEqualTo(120).WithMessage("age must be reasonable");

        RuleFor(u => u.Country)
            .Must(c => c == null || c.Length == 2)
            .WithMessage("country must be ISO 3166-1 alpha-2 (2 letters) or null");
    }

    private static bool HaveLetterAndDigit(string? password) =>
        !string.IsNullOrEmpty(password)
        && password.Any(char.IsLetter)
        && password.Any(char.IsDigit);
}
