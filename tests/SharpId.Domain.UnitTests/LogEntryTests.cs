using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class LogEntryTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void Constructor_sets_values()
    {
        var entry = new LogEntry(Timestamp, "Information", "started");

        Assert.Equal(Timestamp, entry.Timestamp);
        Assert.Equal("Information", entry.Level);
        Assert.Equal("started", entry.Message);
    }

    [Theory]
    [InlineData("", "message")]
    [InlineData(" ", "message")]
    [InlineData("Information", "")]
    public void Constructor_rejects_blank_values(string level, string message) =>
        Assert.ThrowsAny<ArgumentException>(() => new LogEntry(Timestamp, level, message));

    [Fact]
    public void Constructor_rejects_a_level_longer_than_the_column() =>
        Assert.ThrowsAny<ArgumentException>(
            () => new LogEntry(Timestamp, new string('x', LogEntry.MaxLevelLength + 1), "message"));
}
