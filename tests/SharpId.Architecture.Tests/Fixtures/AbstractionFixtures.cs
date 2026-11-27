namespace SharpId.Application.Services
{
    internal interface IMisplacedSender
    {
        void Send();
    }
}

namespace SharpId.Application.Abstractions.Email
{
    internal interface IFixtureSender
    {
        void Send();
    }
}

namespace SharpId.Infrastructure.Jobs
{
    internal sealed class MisplacedSender : SharpId.Application.Services.IMisplacedSender
    {
        public void Send()
        {
        }
    }

    internal sealed class FixtureSender : SharpId.Application.Abstractions.Email.IFixtureSender
    {
        public void Send()
        {
        }
    }
}
