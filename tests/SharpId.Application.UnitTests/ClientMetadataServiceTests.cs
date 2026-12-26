using System.Text;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Options;

namespace SharpId.Application.UnitTests;

public sealed class ClientMetadataServiceTests
{
    private const string ClientId = "https://client.example.com/oauth/client-metadata";
    private const string Name = "Example Assistant";

    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeStore _store = new();
    private readonly FakeFetcher _fetcher = new();
    private readonly FakeLimiter _limiter = new();
    private readonly TestClock _clock = new(Start);
    private readonly TestLogger<ClientMetadataService> _log = new();
    private readonly ClientMetadataOptions _options = new() { Enabled = true, AllowedHosts = { "client.example.com" }, AllowedScopes = { "openid", "orders.read" } };
    private readonly ClientMetadataService _service;

    public ClientMetadataServiceTests() => _service = new(_options, _store, _fetcher, _limiter, _clock, _log);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unknown_client_is_fetched_validated_and_stored_with_its_freshness()
    {
        _fetcher.Answer = Valid() with { Cache = new HttpCacheHeaders { MaxAge = TimeSpan.FromHours(1) } };

        Assert.Null(await AuthorizeAsync());

        Assert.Equal(Name, _store.Client!.Document.ClientName);
        Assert.Equal(Start, _store.Client.ValidatedAt);
        Assert.Equal(Start.AddHours(1), _store.Client.FreshUntil);
        Assert.Equal(1, _limiter.Acquired);
    }

    [Fact]
    public async Task A_fresh_client_is_not_fetched_or_counted_again()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(4);

        Assert.Null(await AuthorizeAsync());
        Assert.Null(await ExchangeAsync());

        Assert.Equal(1, _fetcher.Calls);
        Assert.Equal(1, _limiter.Acquired);
    }

    [Fact]
    public async Task A_stale_client_is_fetched_again_at_both_endpoints_without_counting()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        Assert.Null(await ExchangeAsync());
        _clock.Now = Start.AddMinutes(10);
        Assert.Null(await AuthorizeAsync());

        Assert.Equal(3, _fetcher.Calls);
        Assert.Equal(1, _limiter.Acquired);
        Assert.Equal(_clock.Now, _store.Client!.ValidatedAt);
    }

    [Fact]
    public async Task The_token_endpoint_never_fetches_for_a_client_that_is_not_stored()
    {
        Assert.Equal(ClientMetadataErrors.InvalidClient, (await ExchangeAsync())!.Error);
        Assert.Equal(0, _fetcher.Calls);
    }

    [Fact]
    public async Task Turning_the_feature_off_stops_a_stored_client()
    {
        await AuthorizeAsync();
        _options.Enabled = false;

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await AuthorizeAsync())!.Error);
        Assert.Equal(ClientMetadataErrors.InvalidClient, (await ExchangeAsync())!.Error);
    }

    [Theory]
    [InlineData("other.example.com")]
    [InlineData("client.example.com:8443")]
    [InlineData("example.com")]
    public async Task Removing_the_host_from_the_allowlist_stops_a_stored_client(string remaining)
    {
        await AuthorizeAsync();
        _options.AllowedHosts.Clear();
        _options.AllowedHosts.Add(remaining);

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await AuthorizeAsync())!.Error);
        Assert.Equal(ClientMetadataErrors.InvalidClient, (await ExchangeAsync())!.Error);
        Assert.Equal(1, _fetcher.Calls);
    }

    [Theory]
    [InlineData("client.example.com", "https://client.example.com:8443/a", false)]
    [InlineData("client.example.com:443", "https://client.example.com/a", true)]
    [InlineData("client.example.com:8443", "https://client.example.com:8443/a", true)]
    [InlineData("client.example.com:8443", "https://client.example.com/a", false)]
    [InlineData("client.example.com", "https://sub.client.example.com/a", false)]
    [InlineData("client.example.com", "https://client.example.com./a", false)]
    public void A_host_matches_exactly_with_its_port(string entry, string url, bool allowed) =>
        Assert.Equal(allowed, new ClientMetadataOptions { AllowedHosts = { entry } }.AllowsHost(new Uri(url)));

    [Fact]
    public async Task A_malformed_url_is_refused_without_a_fetch_and_without_reaching_the_log()
    {
        var refusal = await _service.AuthorizeAsync("https://client.example.com/a\nforged entry", Cancellation);

        Assert.Equal(ClientMetadataErrors.InvalidClient, refusal!.Error);
        Assert.Equal(0, _fetcher.Calls);
        Assert.DoesNotContain(_log.Entries, entry => entry.Message.Contains("forged", StringComparison.Ordinal));
    }

    public static TheoryData<ClientMetadataFetchOutcome, int> TemporaryFailures => new()
    {
        { ClientMetadataFetchOutcome.Unreachable, 0 },
        { ClientMetadataFetchOutcome.Answered, 429 },
        { ClientMetadataFetchOutcome.Answered, 500 },
        { ClientMetadataFetchOutcome.Answered, 503 },
    };

    public static TheoryData<ClientMetadataFetchOutcome, int> FinalFailures => new()
    {
        { ClientMetadataFetchOutcome.TooLarge, 200 },
        { ClientMetadataFetchOutcome.AddressRefused, 0 },
        { ClientMetadataFetchOutcome.Answered, 200 },
        { ClientMetadataFetchOutcome.Answered, 204 },
        { ClientMetadataFetchOutcome.Answered, 302 },
        { ClientMetadataFetchOutcome.Answered, 404 },
        { ClientMetadataFetchOutcome.Answered, 410 },
    };

    [Theory]
    [MemberData(nameof(TemporaryFailures))]
    public async Task A_temporary_failure_refuses_an_unknown_client_as_unavailable_and_is_not_remembered(ClientMetadataFetchOutcome outcome, int status)
    {
        _fetcher.Answer = new ClientMetadataFetch(outcome) { StatusCode = status };
        Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await AuthorizeAsync())!.Error);

        _fetcher.Answer = Valid();
        Assert.Null(await AuthorizeAsync());
    }

    [Theory]
    [MemberData(nameof(TemporaryFailures))]
    public async Task A_stored_client_survives_temporary_failures_for_a_day_after_its_last_validation(ClientMetadataFetchOutcome outcome, int status)
    {
        await AuthorizeAsync();
        _fetcher.Answer = new ClientMetadataFetch(outcome) { StatusCode = status };

        _clock.Now = Start.AddHours(24).AddSeconds(-1);
        Assert.Null(await ExchangeAsync());
        Assert.Null(await AuthorizeAsync());

        _clock.Now = Start.AddHours(24);
        Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await ExchangeAsync())!.Error);
        Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await AuthorizeAsync())!.Error);

        _fetcher.Answer = Valid();
        Assert.Null(await ExchangeAsync());
    }

    [Fact]
    public async Task A_failing_host_is_tried_once_a_minute_while_the_stored_copy_serves()
    {
        await AuthorizeAsync();
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Unreachable);
        _clock.Now = Start.AddHours(1);

        await ExchangeAsync();
        _clock.Now = _clock.Now.AddSeconds(59);
        await ExchangeAsync();
        Assert.Equal(2, _fetcher.Calls);

        _clock.Now = _clock.Now.AddSeconds(1);
        await ExchangeAsync();
        Assert.Equal(3, _fetcher.Calls);
    }

    [Theory]
    [MemberData(nameof(FinalFailures))]
    public async Task A_final_failure_stops_a_stored_client_at_once_but_keeps_its_row(ClientMetadataFetchOutcome outcome, int status)
    {
        await AuthorizeAsync();
        var stored = _store.Client!;
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Answer = new ClientMetadataFetch(outcome) { StatusCode = status, Body = "{}"u8.ToArray() };

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await ExchangeAsync())!.Error);
        Assert.Equal(ClientMetadataErrors.InvalidClient, (await AuthorizeAsync())!.Error);
        Assert.Equal(stored with { IsInvalid = true }, _store.Client);

        // The state is written once, not with every refused request.
        Assert.Equal(1, _store.Invalidations);

        _fetcher.Answer = Valid();
        Assert.Null(await ExchangeAsync());
        Assert.False(_store.Client!.IsInvalid);
    }

    [Theory]
    [MemberData(nameof(TemporaryFailures))]
    public async Task An_invalid_client_does_not_return_with_a_temporary_failure(ClientMetadataFetchOutcome outcome, int status)
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Answered) { StatusCode = 404 };
        await ExchangeAsync();
        _fetcher.Answer = new ClientMetadataFetch(outcome) { StatusCode = status };

        for (var request = 0; request < 2; request++)
        {
            Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await ExchangeAsync())!.Error);
            Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await AuthorizeAsync())!.Error);
        }
    }

    [Fact]
    public async Task A_client_another_replica_marked_invalid_stops_during_the_retry_interval_too()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Unreachable);
        Assert.Null(await ExchangeAsync());

        await _store.InvalidateAsync(ClientId, _clock.Now, Cancellation);

        Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, (await ExchangeAsync())!.Error);
    }

    [Fact]
    public async Task A_failure_is_dated_from_the_start_of_its_check()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Answered) { StatusCode = 404 };
        _fetcher.Gate = new TaskCompletionSource();
        var exchange = ExchangeAsync();
        await _fetcher.Started.Task;
        _clock.Now = _clock.Now.AddSeconds(4);
        _fetcher.Gate.SetResult();
        await exchange;

        Assert.Equal(Start.AddMinutes(5), _store.LastCheckedAt);
    }

    [Fact]
    public async Task Fetches_count_while_no_usable_copy_is_stored()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Answered) { StatusCode = 404 };
        await AuthorizeAsync();
        Assert.Equal(1, _limiter.Acquired);

        await AuthorizeAsync();
        Assert.Equal(2, _limiter.Acquired);

        _limiter.RetryAfter = TimeSpan.FromSeconds(30);
        Assert.Equal(TimeSpan.FromSeconds(30), (await AuthorizeAsync())!.RetryAfter);
        Assert.Equal(3, _fetcher.Calls);
    }

    [Fact]
    public async Task Fetches_count_once_the_copy_is_older_than_a_day()
    {
        await AuthorizeAsync();
        _fetcher.Answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Unreachable);
        _clock.Now = Start.AddHours(24).AddSeconds(-1);
        await AuthorizeAsync();
        Assert.Equal(1, _limiter.Acquired);

        _clock.Now = Start.AddHours(24);
        await AuthorizeAsync();
        await AuthorizeAsync();
        Assert.Equal(3, _limiter.Acquired);
    }

    [Fact]
    public async Task A_client_deleted_during_a_token_endpoint_fetch_stays_deleted()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Gate = new TaskCompletionSource();
        var exchange = ExchangeAsync();
        await _fetcher.Started.Task;
        _store.Client = null;
        _fetcher.Gate.SetResult();

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await exchange)!.Error);
        Assert.Null(_store.Client);
    }

    [Fact]
    public async Task An_authorize_request_that_joined_such_a_fetch_still_creates_the_client()
    {
        await AuthorizeAsync();
        _clock.Now = Start.AddMinutes(5);
        _fetcher.Gate = new TaskCompletionSource();
        var exchange = ExchangeAsync();
        await _fetcher.Started.Task;
        var authorize = AuthorizeAsync();
        _store.Client = null;
        _fetcher.Gate.SetResult();

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await exchange)!.Error);
        Assert.Null(await authorize);
        Assert.NotNull(_store.Client);

        // The second fetch is one for a client that is not stored.
        Assert.Equal(3, _fetcher.Calls);
        Assert.Equal(2, _limiter.Acquired);
    }

    [Fact]
    public async Task Simultaneous_requests_share_one_fetch_which_counts_once()
    {
        _fetcher.Gate = new TaskCompletionSource();
        var requests = Enumerable.Range(0, 5).Select(_ => AuthorizeAsync()).ToList();
        _fetcher.Gate.SetResult();

        Assert.All(await Task.WhenAll(requests), Assert.Null);
        Assert.Equal(1, _fetcher.Calls);
        Assert.Equal(1, _limiter.Acquired);
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_fetch_for_the_others()
    {
        _fetcher.Gate = new TaskCompletionSource();
        using var impatient = new CancellationTokenSource();
        var first = _service.AuthorizeAsync(ClientId, impatient.Token);
        var second = AuthorizeAsync();
        await impatient.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        _fetcher.Gate.SetResult();
        Assert.Null(await second);
    }

    [Fact]
    public async Task Over_the_limit_an_unknown_client_is_not_fetched()
    {
        _limiter.RetryAfter = TimeSpan.FromSeconds(30);

        var refusal = await AuthorizeAsync();

        Assert.Equal(ClientMetadataErrors.TemporarilyUnavailable, refusal!.Error);
        Assert.Equal(TimeSpan.FromSeconds(30), refusal.RetryAfter);
        Assert.Equal(0, _fetcher.Calls);
    }

    [Fact]
    public async Task Requests_that_would_not_fetch_do_not_count()
    {
        await _service.AuthorizeAsync("https://client.example.com/", Cancellation);
        await _service.AuthorizeAsync("https://other.example.com/a", Cancellation);
        await ExchangeAsync();

        Assert.Equal(0, _limiter.Acquired);
    }

    [Fact]
    public async Task A_document_that_cannot_be_stored_is_refused()
    {
        _store.Refuses = true;

        Assert.Equal(ClientMetadataErrors.InvalidClient, (await AuthorizeAsync())!.Error);
    }

    [Theory]
    [InlineData("openid")]
    [InlineData("openid", "orders.read", "offline_access")]
    [InlineData]
    public void Listed_scopes_and_offline_access_may_be_requested(params string[] scopes)
    {
        Assert.Null(_service.CheckRequestedScopes(ClientId, scopes));
        Assert.Null(_service.CheckGrantedScopes(ClientId, scopes));
    }

    [Theory]
    [InlineData("email")]
    [InlineData("Orders.read")]
    [InlineData("sharpid.admin")]
    public void Other_scopes_are_refused(string scope)
    {
        Assert.Equal("invalid_scope", _service.CheckRequestedScopes(ClientId, ["openid", scope])!.Error);
        Assert.Equal("invalid_grant", _service.CheckGrantedScopes(ClientId, ["openid", scope])!.Error);
    }

    [Fact]
    public void Reserved_scopes_are_refused_even_when_listed()
    {
        _options.AllowedScopes.Add("sharpid.admin");

        Assert.Equal("invalid_scope", _service.CheckRequestedScopes(ClientId, ["sharpid.admin"])!.Error);
    }

    private static ClientMetadataFetch Valid() => new(ClientMetadataFetchOutcome.Answered)
    {
        StatusCode = 200,
        Body = Encoding.UTF8.GetBytes(
            $$"""{ "client_id": "{{ClientId}}", "client_name": "{{Name}}", "redirect_uris": ["https://client.example.com/callback"] }"""),
    };

    private Task<ClientMetadataRefusal?> AuthorizeAsync() => _service.AuthorizeAsync(ClientId, Cancellation);

    private Task<ClientMetadataRefusal?> ExchangeAsync() => _service.ExchangeAsync(ClientId, Cancellation);

    private sealed class FakeStore : IMetadataClientStore
    {
        public StoredMetadataClient? Client { get; set; }

        public bool Refuses { get; set; }

        public int Invalidations { get; private set; }

        public DateTimeOffset LastCheckedAt { get; private set; }

        public Task<StoredMetadataClient?> FindAsync(string clientId, CancellationToken cancellationToken = default) => Task.FromResult(Client);

        public Task<MetadataClientSaveResult> SaveAsync(
            string clientId, StoredMetadataClient client, bool mayCreate, CancellationToken cancellationToken = default)
        {
            if (Refuses || (Client is null && !mayCreate))
            {
                return Task.FromResult(Refuses ? MetadataClientSaveResult.Refused : MetadataClientSaveResult.Missing);
            }

            Client = client;

            return Task.FromResult(MetadataClientSaveResult.Saved);
        }

        public Task InvalidateAsync(string clientId, DateTimeOffset checkedAt, CancellationToken cancellationToken = default)
        {
            Client = Client! with { IsInvalid = true };
            Invalidations++;
            LastCheckedAt = checkedAt;

            return Task.CompletedTask;
        }
    }

    private sealed class FakeFetcher : IClientMetadataFetcher
    {
        private int _calls;

        public ClientMetadataFetch Answer { get; set; } = Valid();

        public TaskCompletionSource? Gate { get; set; }

        /// <summary>Completes when a gated fetch has begun.</summary>
        public TaskCompletionSource Started { get; } = new();

        public int Calls => _calls;

        public async Task<ClientMetadataFetch> FetchAsync(Uri url, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);

            if (Gate is not null)
            {
                Started.TrySetResult();
                await Gate.Task;
            }

            return Answer;
        }
    }

    private sealed class FakeLimiter : IClientMetadataFetchLimiter
    {
        public int Acquired { get; private set; }

        public TimeSpan? RetryAfter { get; set; }

        public bool TryAcquire(out TimeSpan retryAfter)
        {
            retryAfter = RetryAfter ?? TimeSpan.Zero;
            Acquired += RetryAfter is null ? 1 : 0;

            return RetryAfter is null;
        }
    }
}
