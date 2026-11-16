namespace SharpId.Application.Common;

/// <summary>An expected failure, optionally tied to the input field that caused it.</summary>
public sealed record Error(string Code, string Message, string? Field = null, ErrorKind Kind = ErrorKind.Validation);

/// <summary>What kind of failure an error is, which the API turns into a status code.</summary>
public enum ErrorKind
{
    Validation,
    NotFound,
    Conflict,
}
