using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenIddict.Server;
using OpenIddict.Validation;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;
using static SharpId.Infrastructure.UnitTests.TestServerKeys;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyRefresherTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly IServerKeyRepository _repository = Substitute.For<IServerKeyRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ServerKeyRing _ring = new();
    private readonly OptionsCache<OpenIddictServerOptions> _openIddictOptions = new();
    private readonly OptionsCache<OpenIddictValidationOptions> _validationOptions = new();
    private readonly ManualTimeProvider _clock = new(Now);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Missing_keys_are_created_once_and_loaded()
    {
        var created = new List<ServerKey>();
        await _repository.AddAsync(Arg.Do<ServerKey>(created.Add), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([], created);

        await Refresher().RefreshAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        Assert.True(_ring.WhenLoaded.IsCompletedSuccessfully);
        Assert.Equal([ServerKeyPurpose.Signing, ServerKeyPurpose.Encryption], created.Select(key => key.Purpose));
        Assert.All(created, key => Assert.Equal(1, key.Generation));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Existing_keys_are_loaded_without_creating_any()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(Fresh(Now));

        await Refresher().RefreshAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Losing_the_race_to_another_replica_loads_the_winners_keys()
    {
        var winners = Fresh(Now);
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([], winners);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException());

        await Refresher().RefreshAsync(Cancellation);

        Assert.Equal(winners[0].Id.ToString("N"), _ring.SigningCredentials[0].Key.KeyId);
    }

    [Fact]
    public async Task A_missing_purpose_is_created_with_the_next_generation()
    {
        var signing = Created(ServerKeyPurpose.Signing, 1, Now.AddDays(-10));
        var stored = new List<ServerKey> { signing };
        var created = new List<ServerKey>();
        await _repository.AddAsync(Arg.Do<ServerKey>(key => { created.Add(key); stored.Add(Created(key.Purpose, key.Generation, Now)); }), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([signing], stored);

        await Refresher().RefreshAsync(Cancellation);

        Assert.Equal([(ServerKeyPurpose.Encryption, 1)], created.Select(key => (key.Purpose, key.Generation)));
        Assert.True(_ring.IsLoaded);
    }

    [Fact]
    public async Task Every_key_is_published_with_the_one_in_use_first()
    {
        var old = Created(ServerKeyPurpose.Signing, 1, Now.AddDays(-91));
        var current = Created(ServerKeyPurpose.Signing, 2, Now.AddDays(-3));
        var next = Created(ServerKeyPurpose.Signing, 3, Now.AddHours(-1));
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([old, current, next, Created(ServerKeyPurpose.Encryption, 1, Now)]);

        await Refresher().RefreshAsync(Cancellation);

        Assert.Equal(
            [current.Id.ToString("N"), next.Id.ToString("N"), old.Id.ToString("N")],
            _ring.SigningCredentials.Select(credentials => credentials.Key.KeyId));
    }

    [Fact]
    public async Task A_change_drops_the_cached_openiddict_options_and_an_unchanged_refresh_keeps_them()
    {
        var keys = Fresh(Now);
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(keys);
        var refresher = Refresher();
        await refresher.RefreshAsync(Cancellation);
        var cached = new OpenIddictServerOptions();
        var cachedValidation = new OpenIddictValidationOptions();
        _openIddictOptions.TryAdd(Options.DefaultName, cached);
        _validationOptions.TryAdd(Options.DefaultName, cachedValidation);

        await refresher.RefreshAsync(Cancellation);
        Assert.Same(cached, _openIddictOptions.GetOrAdd(Options.DefaultName, () => new OpenIddictServerOptions()));
        Assert.Same(cachedValidation, _validationOptions.GetOrAdd(Options.DefaultName, () => new OpenIddictValidationOptions()));

        keys.Add(Created(ServerKeyPurpose.Encryption, 2, Now));
        await refresher.RefreshAsync(Cancellation);
        Assert.NotSame(cached, _openIddictOptions.GetOrAdd(Options.DefaultName, () => new OpenIddictServerOptions()));
        Assert.NotSame(cachedValidation, _validationOptions.GetOrAdd(Options.DefaultName, () => new OpenIddictValidationOptions()));
        Assert.Equal(keys[2].Id.ToString("N"), _ring.EncryptingCredentials[0].Key.KeyId);
    }

    [Fact]
    public async Task An_overdue_signing_key_is_replaced_by_one_used_at_once()
    {
        var stale = Created(ServerKeyPurpose.Signing, 1, Now.AddDays(-200));
        var encryption = Created(ServerKeyPurpose.Encryption, 1, Now);
        var stored = new List<ServerKey> { stale, encryption };
        ServerKey? created = null;
        await _repository.AddAsync(Arg.Do<ServerKey>(key => { created = key; stored.Add(Created(key.Purpose, key.Generation, Now)); }), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([stale, encryption], stored);

        await Refresher().RefreshAsync(Cancellation);

        Assert.Equal((ServerKeyPurpose.Signing, 2), (created!.Purpose, created.Generation));
        Assert.Equal(stored[2].Id.ToString("N"), _ring.SigningCredentials[0].Key.KeyId);
    }

    [Fact]
    public async Task A_mounted_certificate_signs_and_no_database_signing_key_is_created()
    {
        using var files = TestCertificates.Pem(Now);
        var created = new List<ServerKey>();
        await _repository.AddAsync(Arg.Do<ServerKey>(created.Add), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([], [Created(ServerKeyPurpose.Encryption, 1, Now)]);

        await Refresher(files.Options).RefreshAsync(Cancellation);

        Assert.Equal([ServerKeyPurpose.Encryption], created.Select(key => key.Purpose));
        Assert.Equal(files.KeyId, Assert.Single(_ring.SigningCredentials).Key.KeyId);
    }

    private ServerKeyRefresher Refresher(SigningCertificateOptions? certificate = null)
    {
        var services = new ServiceCollection()
            .AddScoped(_ => _repository)
            .AddScoped(_ => _unitOfWork)
            .BuildServiceProvider();
        var keys = new KeyOptions();

        if (certificate is not null)
        {
            keys.SigningCertificates.Add(certificate);
        }

        return new ServerKeyRefresher(
            services.GetRequiredService<IServiceScopeFactory>(),
            _ring,
            new SigningCertificates(Options.Create(keys), _clock),
            _openIddictOptions,
            _validationOptions,
            _clock,
            NullLogger<ServerKeyRefresher>.Instance);
    }
}
