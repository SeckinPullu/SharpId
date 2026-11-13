using System.ComponentModel.DataAnnotations;
using System.Net;

namespace SharpId.Application.Options;

public sealed class ProxyOptions : IValidatableObject
{
    public const string SectionName = "Proxy";

    /// <summary>CIDR ranges of proxies whose forwarded headers are trusted.</summary>
    public IList<string> KnownNetworks { get; } = [];

    public IEnumerable<IPNetwork> ParsedKnownNetworks => KnownNetworks.Select(network => IPNetwork.Parse(network.Trim()));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var network in KnownNetworks)
        {
            if (!IPNetwork.TryParse(network?.Trim(), out _))
            {
                yield return new ValidationResult(
                    $"KnownNetworks entry '{network}' is not a CIDR range such as 10.0.0.0/8.", [nameof(KnownNetworks)]);
            }
        }
    }
}
