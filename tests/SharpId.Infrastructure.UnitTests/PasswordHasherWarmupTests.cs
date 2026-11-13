using NSubstitute;
using SharpId.Application.Abstractions.Security;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class PasswordHasherWarmupTests
{
    [Fact]
    public async Task Startup_runs_one_simulated_verification()
    {
        var hasher = Substitute.For<IPasswordHasher>();

        await new PasswordHasherWarmup(hasher).StartAsync(TestContext.Current.CancellationToken);

        hasher.Received(1).SimulateVerification(Arg.Any<string>());
    }
}
