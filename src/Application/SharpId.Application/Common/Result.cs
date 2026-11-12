namespace SharpId.Application.Common;

/// <summary>The outcome of an operation that can fail in expected ways.</summary>
public class Result
{
    protected Result(IReadOnlyList<Error> errors) => Errors = errors;

    public bool IsSuccess => Errors.Count == 0;

    public IReadOnlyList<Error> Errors { get; }

    public static Result Success() => new([]);

    public static Result Failure(params IEnumerable<Error> errors) => new(RequireAny(errors));

    public static Result<T> Success<T>(T value) => new(value, []);

    public static Result<T> Failure<T>(params IEnumerable<Error> errors) => new(default, RequireAny(errors));

    private static List<Error> RequireAny(IEnumerable<Error> errors)
    {
        var list = errors.ToList();

        return list.Count > 0 ? list : throw new ArgumentException("A failure needs at least one error.", nameof(errors));
    }
}

/// <summary>The outcome of an operation that returns a value when it succeeds.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T? value, IReadOnlyList<Error> errors)
        : base(errors) => _value = value;

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");
}
