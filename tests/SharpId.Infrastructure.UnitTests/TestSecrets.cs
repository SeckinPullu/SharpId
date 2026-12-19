namespace SharpId.Infrastructure.UnitTests;

internal static class TestSecrets
{
    public const string Primary = "unit-test-master-secret-0123456789abcdef";
    public const string Other = "another-master-secret-0123456789abcdef";
    public const string Third = "a-third-master-secret-0123456789abcdef";

    // Found by search: both derive the key id b00acfd3, which a 4-byte id makes rare but possible.
    public const string CollidingFirst = "key-id-collision-test-secret-00072001";
    public const string CollidingSecond = "key-id-collision-test-secret-00127898";
}
