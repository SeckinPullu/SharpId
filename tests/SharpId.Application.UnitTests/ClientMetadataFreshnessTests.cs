using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.ClientMetadata;

namespace SharpId.Application.UnitTests;

public sealed class ClientMetadataFreshnessTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 5)]
    [InlineData(299, 5)]
    [InlineData(600, 10)]
    [InlineData(86_400, 1440)]
    [InlineData(31_536_000, 1440)]
    public void Max_age_is_kept_between_five_minutes_and_a_day(int seconds, int minutes) =>
        AssertLifetime(minutes, new HttpCacheHeaders { MaxAge = TimeSpan.FromSeconds(seconds) });

    [Fact]
    public void An_answer_without_cache_headers_is_fresh_for_the_minimum() => AssertLifetime(5, new HttpCacheHeaders());

    [Fact]
    public void No_store_and_no_cache_win_over_max_age()
    {
        AssertLifetime(5, new HttpCacheHeaders { NoStore = true, MaxAge = TimeSpan.FromHours(1) });
        AssertLifetime(5, new HttpCacheHeaders { NoCache = true, MaxAge = TimeSpan.FromHours(1) });
    }

    [Fact]
    public void Age_shortens_the_lifetime()
    {
        AssertLifetime(40, new HttpCacheHeaders { MaxAge = TimeSpan.FromHours(1), Age = TimeSpan.FromMinutes(20) });
        AssertLifetime(5, new HttpCacheHeaders { MaxAge = TimeSpan.FromHours(1), Age = TimeSpan.FromHours(2) });
    }

    [Fact]
    public void Expires_counts_from_the_answers_own_date_and_only_without_max_age()
    {
        AssertLifetime(30, new HttpCacheHeaders { Expires = Now.AddMinutes(30) });
        AssertLifetime(30, new HttpCacheHeaders { Expires = Now.AddMinutes(-30), Date = Now.AddMinutes(-60) });
        AssertLifetime(5, new HttpCacheHeaders { Expires = Now.AddDays(-1) });
        AssertLifetime(5, new HttpCacheHeaders { Expires = DateTimeOffset.MinValue, Age = TimeSpan.FromDays(1) });
        AssertLifetime(10, new HttpCacheHeaders { Expires = Now.AddHours(5), MaxAge = TimeSpan.FromMinutes(10) });
    }

    private static void AssertLifetime(int minutes, HttpCacheHeaders headers) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), ClientMetadataFreshness.LifetimeOf(headers, Now));
}
