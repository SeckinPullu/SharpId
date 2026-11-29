using QRCoder;

namespace SharpId.Application.Services
{
    internal sealed class QrCodeConsumer
    {
        public QRCodeGenerator Create() => new();
    }
}

namespace SharpId.Infrastructure.Security
{
    internal sealed class FixtureQrRenderer
    {
        public QRCodeGenerator Create() => new();
    }
}
