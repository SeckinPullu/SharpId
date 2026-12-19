using SharpId.Domain.Entities;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class SecretRotationGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static string Primary => DerivedKeys.HexIdOf(TestSecrets.Primary);

    private static string Other => DerivedKeys.HexIdOf(TestSecrets.Other);

    [Fact]
    public void A_missing_record_passes_since_the_rotation_job_creates_it() =>
        Assert.Null(SecretRotationGuard.Problem(null, DerivedKeys.From(TestSecrets.Primary)));

    [Fact]
    public void A_completed_rotation_for_the_master_secret_passes() =>
        Assert.Null(SecretRotationGuard.Problem(SecretRotation.CreateCompleted(Primary, [], Now), DerivedKeys.From(TestSecrets.Primary)));

    [Fact]
    public void A_running_rotation_passes_while_the_previous_secret_is_configured() =>
        Assert.Null(SecretRotationGuard.Problem(
            SecretRotation.Start(Primary, "User", Now), DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other])));

    [Fact]
    public void A_target_that_only_a_previous_secret_derives_passes_so_secrets_can_be_swapped_back() =>
        Assert.Null(SecretRotationGuard.Problem(
            SecretRotation.Start(Other, "User", Now), DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Other])));

    [Fact]
    public void A_target_no_configured_secret_derives_is_a_wrong_secret()
    {
        var problem = SecretRotationGuard.Problem(
            SecretRotation.CreateCompleted(Other, [], Now), DerivedKeys.From(TestSecrets.Primary, [TestSecrets.Third]));

        Assert.NotNull(problem);
        Assert.Contains($"encrypted with key {Other}, which no configured secret derives", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(TestSecrets.Primary, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_running_rotation_without_previous_secrets_means_the_old_secret_was_removed_too_early()
    {
        var problem = SecretRotationGuard.Problem(SecretRotation.Start(Primary, "User", Now), DerivedKeys.From(TestSecrets.Primary));

        Assert.NotNull(problem);
        Assert.Contains($"with key {Primary} has not finished, but Encryption__PreviousSecrets is empty", problem, StringComparison.Ordinal);
    }
}
