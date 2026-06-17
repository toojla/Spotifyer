using Azure.Data.Tables;
using Microsoft.Extensions.DependencyInjection;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Ingest;

namespace Spotifyer.Storage;

public static class TableNames
{
    public const string Plays = "plays";
    public const string Artists = "artists";
    public const string SyncState = "syncstate";
    public const string Tokens = "tokens";
    public const string Meta = "meta";

    public static readonly string[] All = { Plays, Artists, SyncState, Tokens, Meta };
}

public static class StorageRegistration
{
    /// <summary>Registers the Table-backed stores + the Core ingestor. Assumes a TableServiceClient is registered.</summary>
    public static IServiceCollection AddSpotifyerStorage(this IServiceCollection services)
    {
        services.AddSingleton<IArtistStore, TableArtistStore>();
        services.AddSingleton<IPlayStore, TablePlayStore>();
        services.AddSingleton<ISyncStateStore, TableSyncStateStore>();
        services.AddSingleton<ITokenStore, TableTokenStore>();
        services.AddSingleton<IStatsStore, TableStatsStore>();
        services.AddSingleton<PlayIngestor>();
        return services;
    }

    /// <summary>Creates all tables if missing. Call once at startup before serving requests.</summary>
    public static async Task EnsureTablesAsync(TableServiceClient service, CancellationToken ct = default)
    {
        foreach (var name in TableNames.All)
            await service.GetTableClient(name).CreateIfNotExistsAsync(cancellationToken: ct);
    }
}