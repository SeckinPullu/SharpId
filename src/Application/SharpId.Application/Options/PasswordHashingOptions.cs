using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class PasswordHashingOptions
{
    public const string SectionName = "PasswordHashing";
    public const int MinimumIterations = 210_000;

    [Range(MinimumIterations, int.MaxValue)]
    public int Iterations { get; set; } = MinimumIterations;
}
