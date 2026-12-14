namespace Gcmp.SharedKernel;

/// <summary>A single field-level validation failure, localized for the caller.</summary>
public sealed record FieldError(string Field, string Code, string Message, IReadOnlyDictionary<string, object?>? Params = null);

/// <summary>Base type for expected application failures that map to HTTP problem responses.</summary>
public abstract class AppException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    public abstract int StatusCode { get; }
}

public sealed class ValidationFailedException(IReadOnlyList<FieldError> errors, string message = "One or more fields are invalid.")
    : AppException("validation.failed", message)
{
    public IReadOnlyList<FieldError> Errors { get; } = errors;
    public override int StatusCode => 400;
}

public sealed class BusinessRuleException(string code, string message) : AppException(code, message)
{
    public override int StatusCode => 400;
}

public sealed class NotFoundException(string message = "The requested resource was not found.") : AppException("not-found", message)
{
    public override int StatusCode => 404;
}

public sealed class ForbiddenException(string message = "You are not allowed to perform this operation.", string code = "forbidden")
    : AppException(code, message)
{
    public override int StatusCode => 403;
}

public sealed class UnauthorizedException(string message = "Authentication is required.", string code = "unauthorized")
    : AppException(code, message)
{
    public override int StatusCode => 401;
}

public sealed class ConflictException(string code, string message) : AppException(code, message)
{
    public override int StatusCode => 409;
}
