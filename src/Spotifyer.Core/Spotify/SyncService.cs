using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Ingest;

namespace Spotifyer.Core.Spotify;

public sealed class SyncSummary
{
    public int Pages { get; set; }
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public long? CursorMs { get; set; }
}

/// <summary>
/// Pulls new plays from recently-played using the stored 'after' cursor, ingests them, and
/// advances sync state. Because recently-played only retains ~50 plays, this is forward-only
/// incremental capture (not a backfill) - run it regularly (the timer + on-demand /api/sync).
/// </summary>
public sealed class SyncService(ISpotifyGateway gateway, PlayIngestor ingestor, ISyncStateStore syncState)
{
    public async Task<SyncSummary> SyncAsync(int? maxPages, CancellationToken ct)
    {
        var summary = new SyncSummary();
        var nowUtc = TimeWindow.ToUtcIso(DateTimeOffset.UtcNow);

        var existing = await syncState.GetAsync(ct);
        var cursorMs = existing?.LastAfterMs;
        var highWaterMs = cursorMs;

        while (maxPages is null || summary.Pages < maxPages)
        {
            ct.ThrowIfCancellationRequested();
            var page = await gateway.GetRecentlyPlayedAsync(cursorMs, ct);
            summary.Pages++;

            if (page.Plays.Count == 0)
                break;

            var result = await ingestor.IngestBatchAsync(page.Plays, ct);
            summary.Inserted += result.Inserted;
            summary.Deduped += result.Deduped;

            if (page.MaxPlayedAtMs is not long max || (cursorMs is long c && max <= c))
                break;   // no forward progress -> done

            if (highWaterMs is null || max > highWaterMs)
                highWaterMs = max;
            cursorMs = max;
        }

        summary.CursorMs = highWaterMs;

        // Persist cursor + rotate run timestamps (prev_run = the run before this one).
        await syncState.SaveAsync(new SyncState
        {
            LastAfterMs = highWaterMs,
            LastPlayedUtc = highWaterMs is long hw
                ? TimeWindow.ToUtcIso(DateTimeOffset.FromUnixTimeMilliseconds(hw))
                : existing?.LastPlayedUtc,
            LastRunUtc = nowUtc,
            PrevRunUtc = existing?.LastRunUtc,
        }, ct);

        return summary;
    }
}