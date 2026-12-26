namespace SharpId.Infrastructure.Jobs
{
    internal sealed class HttpConsumer
    {
        public HttpClient Create() => new();
    }
}

namespace SharpId.Infrastructure.ClientMetadata
{
    internal sealed class FixtureFetcher
    {
        public HttpClient Create() => new();
    }
}
