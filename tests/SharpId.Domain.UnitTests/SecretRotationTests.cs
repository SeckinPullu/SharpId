using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class SecretRotationTests
{
    private const string Target = "0a1b2c3d";
    private const string Other = "ffee0011";
    private const string Third = "12345678";

    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_completed_rotation_has_no_cursor()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [], Now);

        Assert.Equal(SecretRotation.SingletonId, rotation.Id);
        Assert.Equal(Target, rotation.TargetKeyId);
        Assert.True(rotation.IsCompleted);
        Assert.Equal(Now, rotation.CompletedAt);
        Assert.Equal(Now, rotation.StartedAt);
        Assert.Null(rotation.EntityType);
        Assert.Null(rotation.LastId);
        Assert.NotEqual(Guid.Empty, rotation.Version);
    }

    [Fact]
    public void A_started_rotation_begins_at_the_first_record_of_the_first_entity_type()
    {
        var rotation = SecretRotation.Start(Target, "DataProtectionKey", Now);

        Assert.Equal(SecretRotation.SingletonId, rotation.Id);
        Assert.Equal(Target, rotation.TargetKeyId);
        Assert.False(rotation.IsCompleted);
        Assert.Null(rotation.CompletedAt);
        Assert.Equal("DataProtectionKey", rotation.EntityType);
        Assert.Null(rotation.LastId);
    }

    [Fact]
    public void Advancing_moves_the_cursor_and_changes_the_version()
    {
        var rotation = SecretRotation.Start(Target, "User", Now);
        var version = rotation.Version;
        var lastId = Guid.NewGuid();

        rotation.Advance(lastId);

        Assert.Equal(lastId, rotation.LastId);
        Assert.Equal("User", rotation.EntityType);
        Assert.NotEqual(version, rotation.Version);
    }

    [Fact]
    public void Moving_to_another_entity_type_resets_the_cursor()
    {
        var rotation = SecretRotation.Start(Target, "ServerKey", Now);
        rotation.Advance(Guid.NewGuid());
        var version = rotation.Version;

        rotation.MoveTo("User");

        Assert.Equal("User", rotation.EntityType);
        Assert.Null(rotation.LastId);
        Assert.NotEqual(version, rotation.Version);
    }

    [Fact]
    public void Completing_clears_the_cursor_and_records_the_time()
    {
        var rotation = SecretRotation.Start(Target, "User", Now);
        rotation.Advance(Guid.NewGuid());
        var version = rotation.Version;

        rotation.Complete([], Now.AddHours(1));

        Assert.True(rotation.IsCompleted);
        Assert.Equal(Now.AddHours(1), rotation.CompletedAt);
        Assert.Null(rotation.EntityType);
        Assert.Null(rotation.LastId);
        Assert.NotEqual(version, rotation.Version);
    }

    [Fact]
    public void A_completed_rotation_cannot_move_on()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [], Now);

        Assert.Throws<InvalidOperationException>(() => rotation.Advance(Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => rotation.MoveTo("User"));
        Assert.Throws<InvalidOperationException>(() => rotation.Complete([], Now));
    }

    [Fact]
    public void Restarting_starts_over_for_the_new_target()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [], Now);
        var version = rotation.Version;

        rotation.Restart(Other, "DataProtectionKey", Now.AddDays(1));

        Assert.Equal(Other, rotation.TargetKeyId);
        Assert.False(rotation.IsCompleted);
        Assert.Null(rotation.CompletedAt);
        Assert.Equal(Now.AddDays(1), rotation.StartedAt);
        Assert.Equal("DataProtectionKey", rotation.EntityType);
        Assert.Null(rotation.LastId);
        Assert.NotEqual(version, rotation.Version);
    }

    [Fact]
    public void Restarting_a_running_rotation_drops_its_cursor()
    {
        var rotation = SecretRotation.Start(Target, "User", Now);
        rotation.Advance(Guid.NewGuid());

        rotation.Restart(Other, "DataProtectionKey", Now);

        Assert.Equal("DataProtectionKey", rotation.EntityType);
        Assert.Null(rotation.LastId);
    }

    [Fact]
    public void A_completed_rotation_covers_its_target_and_the_configured_keys()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [Target, Other], Now);

        Assert.Equal($"{Target},{Other}", rotation.CoveredKeyIds);
        Assert.True(rotation.Covers(Target));
        Assert.True(rotation.Covers(Other));
        Assert.False(rotation.Covers(Third));
    }

    [Fact]
    public void Completing_records_the_configured_keys_with_the_target_first()
    {
        var rotation = SecretRotation.Start(Target, "User", Now);

        rotation.Complete([Other], Now);

        Assert.Equal($"{Target},{Other}", rotation.CoveredKeyIds);
        Assert.True(rotation.Covers(Other));
    }

    [Fact]
    public void A_running_rotation_covers_no_key()
    {
        var rotation = SecretRotation.Start(Target, "User", Now);

        Assert.Null(rotation.CoveredKeyIds);
        Assert.False(rotation.Covers(Target));
    }

    [Fact]
    public void Restarting_forgets_the_covered_keys()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [Other], Now);

        rotation.Restart(Third, "User", Now);

        Assert.Null(rotation.CoveredKeyIds);
        Assert.False(rotation.Covers(Other));
    }

    [Fact]
    public void A_completed_row_written_before_covered_keys_existed_covers_its_target_only()
    {
        var rotation = SecretRotation.CreateCompleted(Target, [Other], Now);
        typeof(SecretRotation).GetProperty(nameof(SecretRotation.CoveredKeyIds))!.SetValue(rotation, null);

        Assert.True(rotation.Covers(Target));
        Assert.False(rotation.Covers(Other));
    }

    [Fact]
    public void Covered_keys_must_be_key_ids_and_fit_the_column()
    {
        Assert.Throws<ArgumentException>(() => SecretRotation.CreateCompleted(Target, ["NOT-HEX!"], Now));
        Assert.Throws<ArgumentException>(() => SecretRotation.Start(Target, "User", Now).Complete(["0a1b2c3"], Now));

        var tooMany = Enumerable.Range(0, 60).Select(index => index.ToString("x8", System.Globalization.CultureInfo.InvariantCulture));
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => SecretRotation.CreateCompleted(Target, tooMany, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0A1B2C3D")]
    [InlineData("0a1b2c3")]
    [InlineData("0a1b2c3d4")]
    [InlineData("0a1b2c3g")]
    public void A_key_id_must_be_eight_lowercase_hex_digits(string keyId)
    {
        Assert.Throws<ArgumentException>(() => SecretRotation.CreateCompleted(keyId, [], Now));
        Assert.Throws<ArgumentException>(() => SecretRotation.Start(keyId, "User", Now));
        Assert.Throws<ArgumentException>(() => SecretRotation.CreateCompleted(Target, [], Now).Restart(keyId, "User", Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void An_entity_type_is_required(string entityType)
    {
        Assert.ThrowsAny<ArgumentException>(() => SecretRotation.Start(Target, entityType, Now));
        Assert.ThrowsAny<ArgumentException>(() => SecretRotation.Start(Target, "User", Now).MoveTo(entityType));
    }

    [Fact]
    public void An_entity_type_longer_than_the_column_is_rejected() =>
        Assert.ThrowsAny<ArgumentException>(
            () => SecretRotation.Start(Target, new string('e', SecretRotation.MaxEntityTypeLength + 1), Now));
}
