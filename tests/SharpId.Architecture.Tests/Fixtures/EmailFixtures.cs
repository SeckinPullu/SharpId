using MimeKit;

namespace SharpId.Infrastructure.Jobs
{
    internal sealed class MimeConsumer
    {
        public MimeMessage Compose() => new();
    }
}

namespace SharpId.Infrastructure.Email
{
    internal sealed class FixtureMailer
    {
        public MimeMessage Compose() => new();
    }
}
