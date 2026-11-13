namespace SharpId.Application.Common;

/// <summary>An expected failure, optionally tied to the input field that caused it.</summary>
public sealed record Error(string Code, string Message, string? Field = null);
