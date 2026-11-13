using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Creates missing server keys and loads them once, retrying while the database is not ready.</summary>
internal sealed class ServerKeyLoader(
    IServiceScopeFactory scopeFactory,
    ServerKeyRing ring,
    ILogger<ServerKeyLoader> logger) : IHostedService, IDisposable
{
    private const int FirstGeneration = 1;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource _stopping = new();
    private Task? _retrying;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Runs after the migration service, so the first attempt usually succeeds before requests arrive.
        if (await TryLoadAsync(attempt: 1, cancellationToken))
        {
            return;
        }

        _retrying = RetryAsync(_stopping.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();

        if (_retrying is not null)
        {
            await _retrying.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // Cancels without disposing, like BackgroundService: a second StopAsync may arrive after disposal.
    public void Dispose() => _stopping.Cancel();

    private async Task RetryAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 2; !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await Task.Delay(RetryDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (await TryLoadAsync(attempt, stoppingToken))
            {
                return;
            }
        }
    }

    private async Task<bool> TryLoadAsync(int attempt, CancellationToken cancellationToken)
    {
        try
        {
            var keys = await ReadAsync(cancellationToken);

            if (keys.Count < Enum.GetValues<ServerKeyPurpose>().Length)
            {
                await CreateMissingAsync(keys, cancellationToken);
                keys = await ReadAsync(cancellationToken);
            }

            ring.Load(
                ServerKeyMaterial.ToSigningCredentials(Latest(keys, ServerKeyPurpose.Signing)),
                ServerKeyMaterial.ToEncryptingCredentials(Latest(keys, ServerKeyPurpose.Encryption)));
            logger.LogInformation("Server keys loaded");

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The database may be unreachable or still missing its migrations.
            logger.LogWarning(exception, "Loading server keys failed on attempt {Attempt}; SharpId answers 503 until it succeeds", attempt);

            return false;
        }
    }

    private async Task<IReadOnlyList<ServerKey>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IServerKeyRepository>().ListAsync(cancellationToken);
    }

    private async Task CreateMissingAsync(IReadOnlyList<ServerKey> existing, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IServerKeyRepository>();

        foreach (var purpose in Enum.GetValues<ServerKeyPurpose>().Where(purpose => existing.All(key => key.Purpose != purpose)))
        {
            await repository.AddAsync(ServerKeyMaterial.Generate(purpose, FirstGeneration), cancellationToken);
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
            logger.LogInformation("Created the first server keys");
        }
        // Another replica created them first; reading again picks up its keys.
        catch (UniqueConstraintViolationException)
        {
            logger.LogInformation("Another replica created the server keys first");
        }
    }

    private static ServerKey Latest(IReadOnlyList<ServerKey> keys, ServerKeyPurpose purpose) =>
        keys.Where(key => key.Purpose == purpose).MaxBy(key => key.Generation)
        ?? throw new InvalidOperationException($"No {purpose} key exists.");
}
