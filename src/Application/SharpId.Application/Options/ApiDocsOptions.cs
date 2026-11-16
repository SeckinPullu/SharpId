namespace SharpId.Application.Options;

public sealed class ApiDocsOptions
{
    public const string SectionName = "ApiDocs";

    /// <summary>Serves the OpenAPI document and Scalar; left out, they are on in Development only.</summary>
    public bool? Enabled { get; set; }
}
