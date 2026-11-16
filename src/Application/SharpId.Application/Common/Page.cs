namespace SharpId.Application.Common;

/// <summary>One page of a list and the number of items in the whole list.</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, int Total);

/// <summary>Which part of a list to return.</summary>
public sealed record PageRequest(int Offset = 0, int Limit = PageRequest.DefaultLimit)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>The errors of an out-of-range offset or limit; empty when the request is usable.</summary>
    public IReadOnlyList<Error> Validate()
    {
        var errors = new List<Error>();

        if (Offset < 0)
        {
            errors.Add(new Error("page.offset_invalid", "Offset must be zero or more.", nameof(Offset)));
        }

        if (Limit is < 1 or > MaxLimit)
        {
            errors.Add(new Error("page.limit_invalid", $"Limit must be 1 to {MaxLimit}.", nameof(Limit)));
        }

        return errors;
    }
}
