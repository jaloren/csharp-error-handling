using ErrorHandling.Patterns.Errors;

namespace ErrorHandling.Patterns.Validation;

public sealed record FieldError(string Field, string Problem);

/// <summary>Every problem with the input at once, rather than the first one found.</summary>
public sealed record Invalid(IReadOnlyList<FieldError> Errors) : IError
{
    public string Code => "invalid";
    public string Message => string.Join("; ", Errors.Select(e => $"{e.Field}: {e.Problem}"));
}

public sealed record NewUser(string Id, string Email);

public union ValidateResult(NewUser, Invalid);

public static class NewUserValidator
{
    public static ValidateResult Validate(string? id, string? email)
    {
        var errors = new List<FieldError>();
        if (string.IsNullOrWhiteSpace(id))
        {
            errors.Add(new FieldError("id", "is required"));
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            errors.Add(new FieldError("email", "is required"));
        }
        else if (!email.Contains('@'))
        {
            errors.Add(new FieldError("email", "is not an email address"));
        }

        return errors.Count == 0 ? new NewUser(id!, email!) : new Invalid(errors);
    }
}
