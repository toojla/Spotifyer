using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Import;

/// <summary>Running counts produced while parsing a GDPR export (filled by the parser).</summary>
public sealed class GdprParseSummary
{
    public int FilesProcessed { get; set; }
    public int RecordsRead { get; set; }
    public int PodcastsSkipped { get; set; }
    public int NoArtistSkipped { get; set; }
    public int MalformedSkipped { get; set; }
}

/// <summary>
/// Parses a Spotify "Extended streaming history" export (folder, .zip, or single .json) into a
/// stream of <see cref="Play"/> objects. Pure parsing — no storage. The CLI reuses this to build
/// batches it POSTs to the Function's ingest endpoint.
/// </summary>
public sealed class GdprRecordParser
{
    private const string AudioPrefix = "Streaming_History_Audio";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public async IAsyncEnumerable<Play> ParseAsync(
        string path,
        GdprParseSummary summary,
        Action<string>? onWarn = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var (_, openStream) in EnumerateSources(path, onWarn))
        {
            summary.FilesProcessed++;
            using var stream = openStream();

            await foreach (var record in JsonSerializer.DeserializeAsyncEnumerable<GdprRecord>(stream, JsonOptions, ct))
            {
                ct.ThrowIfCancellationRequested();
                if (record is null)
                    continue;

                summary.RecordsRead++;
                var play = MapRecord(record, summary);
                if (play is not null)
                    yield return play;
            }
        }
    }

    private static Play? MapRecord(GdprRecord record, GdprParseSummary summary)
    {
        if (string.IsNullOrWhiteSpace(record.ArtistName))
        {
            if (!string.IsNullOrWhiteSpace(record.EpisodeName) || !string.IsNullOrWhiteSpace(record.EpisodeShowName))
                summary.PodcastsSkipped++;
            else
                summary.NoArtistSkipped++;
            return null;
        }

        if (string.IsNullOrWhiteSpace(record.Ts) ||
            !DateTimeOffset.TryParse(record.Ts, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ts))
        {
            summary.MalformedSkipped++;
            return null;
        }

        return new Play
        {
            PlayedAtUtc = Keys.TruncateToSecondUtc(ts),
            SpotifyArtistId = null,
            ArtistName = record.ArtistName!,
            TrackName = record.TrackName,
            TrackUri = record.TrackUri,
            AlbumName = record.AlbumName,
            MsPlayed = record.MsPlayed,
            Source = PlaySource.Gdpr,
        };
    }

    private static IEnumerable<(string Name, Func<Stream> Open)> EnumerateSources(string path, Action<string>? onWarn)
    {
        if (Directory.Exists(path))
        {
            var files = Directory.EnumerateFiles(path, $"{AudioPrefix}*.json", SearchOption.AllDirectories).ToList();
            if (files.Count == 0)
            {
                onWarn?.Invoke($"No {AudioPrefix}*.json found in folder; falling back to all *.json files.");
                files = Directory.EnumerateFiles(path, "*.json", SearchOption.AllDirectories).ToList();
            }
            foreach (var file in files)
                yield return (Path.GetFileName(file), () => File.OpenRead(file));
            yield break;
        }

        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            var archive = ZipFile.OpenRead(path);
            var entries = archive.Entries
                .Where(e => Path.GetFileName(e.FullName).StartsWith(AudioPrefix, StringComparison.OrdinalIgnoreCase)
                            && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (entries.Count == 0)
            {
                onWarn?.Invoke($"No {AudioPrefix}*.json in zip; falling back to all *.json entries.");
                entries = archive.Entries
                    .Where(e => e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            foreach (var entry in entries)
                yield return (entry.FullName, () => entry.Open());
            yield break;
        }

        if (File.Exists(path))
        {
            yield return (Path.GetFileName(path), () => File.OpenRead(path));
            yield break;
        }

        throw new FileNotFoundException($"Import path not found: {path}");
    }
}