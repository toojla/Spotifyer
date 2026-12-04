# Spotifyer handbook

A task-oriented guide to every CLI command: what it answers, handy invocations, and what the
output looks like. All sample outputs below are **real captured runs** against the synthetic
sample dataset (`samples/Streaming_History_Audio_sample.json` — 8 plays, 5 artists, 2024–2025);
your numbers will be bigger. Setup and architecture live in [README.md](README.md); deployment
in [iac/README.md](iac/README.md).

Reading the output: **"minutes approximate"** means API-sourced plays count full track duration
(the API doesn't report listened time); GDPR-imported plays are exact. **Years and hours are
UTC** everywhere.

## Set up once

Every example below assumes the `spotifyer` command is on your PATH — grab it from the latest GitHub
Release as described in [Install the CLI](README.md#install-the-cli), then:

```powershell
spotifyer config set-url https://<your-function>.azurewebsites.net
spotifyer config set-key (az functionapp keys list -g rg-spotifyer-prod -n <your-function> --query "functionKeys.default" -o tsv)
spotifyer login --client-id <SPOTIFY_CLIENT_ID>   # browser PKCE; token is stored server-side
```

`spotifyer config` shows what's saved (the key is printed masked). Config lives in
`%APPDATA%\Spotifyer\config.json`. Overrides: `--api-url` flag > `$SPOTIFYER_API_URL` > saved;
key: `$SPOTIFYER_API_KEY` > saved.

## Daily use

### `status` — is everything alive, what's in the store?

```
> spotifyer status
Artists:        5
Plays:          8  (api: 0, gdpr: 8)
Coverage:       2024-02-10T08:00:00Z  ->  2025-07-04T22:10:00Z
Last sync:      never
Genres:         3 artists matched  (3 checked, 2 pending - run 'spotifyer enrich')
Auth:           not logged in (run 'spotifyer login')

Note: years are computed in UTC.
```

The `Genres` line is the enrichment progress tracker: *checked* counts artists already looked
up (matched or not), *pending* is what `spotifyer enrich` still has to work through.

### `sync` — pull recently-played right now

The timer does this every 2 hours anyway; run it manually if you want plays to show up
straight away (Spotify only retains your ~50 most recent plays).

### `history` — the last things you played

```
> spotifyer history --limit 5
When (UTC)       | Artist           | Track                         | Min | Source
-----------------+------------------+-------------------------------+-----+-------
2025-07-04 22:10 | Fred again..     | Delilah (pull me out of this) | 3   | gdpr
2025-03-03 18:49 | Khruangbin       | August 10                     | 3   | gdpr
2025-03-03 18:45 | Khruangbin       | Maria Tambien                 | 4   | gdpr
2025-01-15 09:30 | Tame Impala      | The Less I Know the Better    | 3   | gdpr
2024-11-01 12:00 | Boards of Canada | Roygbiv                       | 2   | gdpr
```

## Analytics

### `top` / `top-tracks` — most-played artists or tracks for a year

```
> spotifyer top-tracks --year 2025
Top tracks in 2025 (by plays)
# | Track                         | Artist       | Plays | Minutes
--+-------------------------------+--------------+-------+--------
1 | Maria Tambien                 | Khruangbin   | 1     | 4
2 | Delilah (pull me out of this) | Fred again.. | 1     | 3
3 | The Less I Know the Better    | Tame Impala  | 1     | 3
4 | August 10                     | Khruangbin   | 1     | 3
```

Handy: `spotifyer top --year 2015 --by minutes --limit 25`. When ranking by minutes with API
plays in the mix, a note reminds you minutes are approximate for those.

Add `--month 1-12` to narrow any of `top`, `top-tracks` and `top-genres` to one calendar month
of `--year` (the current year if omitted). To list *every* artist you played that month, raise
the limit:

```
> spotifyer top --year 2025 --month 3 --limit 500
Top artists in March 2025 (by plays)
# | Artist      | Plays | Minutes
--+-------------+-------+--------
1 | Khruangbin  | 2     | 7
```

Months are UTC, like everything else here — a play just after midnight local time on the 1st
can land in the previous month.

### `top-genres` — what did you actually listen to?

Needs genre data — run `spotifyer enrich` first (see Data management).

```
> spotifyer top-genres --year 2025
Top genres in 2025 (by plays)
#  | Genre            | Plays | Minutes | Artists
---+------------------+-------+---------+--------
1  | psychedelic rock | 5     | 18      | 2
2  | surf             | 3     | 11      | 1
3  | alternative rock | 3     | 11      | 1
4  | blues            | 3     | 11      | 1
5  | dub              | 3     | 11      | 1
6  | neo-psychedelia  | 2     | 6       | 1

Coverage: 100% of 2025's plays have genre data (6/6). Plays count toward every genre of the
artist, so genres overlap. Run 'spotifyer enrich' to grow coverage (name-matched via MusicBrainz).
```

A play counts toward *every* genre of its artist (so percentages overlap by design), and
coverage grows as `enrich` works through your backlog — it matches by name, so even your
oldest GDPR-only artists qualify.

### `wrapped` — the year-in-review

```
> spotifyer wrapped --year 2025
Wrapped 2025
Total plays:      4
Total minutes:    14
Distinct artists: 3  (new this year: 2)
Distinct tracks:  4
Top artist:       Khruangbin  (2 plays, 7 min)
Top track:        Maria Tambien - Khruangbin  (1 plays)
Sources:          api 0, gdpr 4
Skip rate:        0% (of 4 GDPR plays; API plays carry no listened-time)

Month | Plays |
------+-------+-------------------------------
Jan   | 1     | ###############
Feb   | 0     |
Mar   | 2     | ##############################
...
```

Skip rate counts GDPR plays under 30 seconds; a year with only API plays shows `n/a` (the API
doesn't report listened time, so skips are unknowable there).

### `artist` — deep-dive one artist across all years

```
> spotifyer artist "Tame Impala"
Tame Impala
First heard:   2024-05-21
Spotify id:    (none - GDPR only so far)
Genres:        (none - run 'spotifyer enrich')
Total plays:   2
Total minutes: 11

Year | Plays | Minutes |
-----+-------+---------+-------------------------------
2024 | 1     | 7       | ##############################
2025 | 1     | 3       | ##############################

Top tracks
# | Track                      | Plays | Minutes
--+----------------------------+-------+--------
1 | Let It Happen              | 1     | 7
2 | The Less I Know the Better | 1     | 3
```

Names match case-insensitively with collapsed whitespace ("daft   PUNK" finds Daft Punk).
Unknown artist → a friendly error and exit code 1.

### `compare` — two years side by side

```
> spotifyer compare 2024 2025
Compare 2024 vs 2025
Plays:            4 -> 4  (+0%)
Minutes:          19 -> 14  (-26.3%)
Distinct artists: 3 -> 3  (shared: 1)

New in 2025
# | Artist       | Plays | Minutes
--+--------------+-------+--------
1 | Khruangbin   | 2     | 7
2 | Fred again.. | 1     | 3

Dropped from 2024
# | Artist           | Plays | Minutes
--+------------------+-------+--------
1 | Daft Punk        | 2     | 8
2 | Boards of Canada | 1     | 2

Shared
# | Artist      | Plays | Minutes
--+-------------+-------+--------
1 | Tame Impala | 1     | 3
```

### `forgotten` — rediscovery candidates

Artists that peaked at ≥ `--min-plays` in some year and have zero plays in the last 12 months:

```
> spotifyer forgotten --min-plays 1
Forgotten favorites (>=1 plays in a year, nothing since 2025-08-07)
# | Artist           | Peak year | Peak plays | Total plays | Last played
--+------------------+-----------+------------+-------------+------------
1 | Daft Punk        | 2024      | 2          | 2           | 2024-02-10
2 | Khruangbin       | 2025      | 2          | 2           | 2025-03-03
...
```

With real data the default `--min-plays 25` keeps this to genuine former favorites.

### `clock` — when do you listen?

```
> spotifyer clock --year 2024
Listening clock 2024  (4 plays)

Hour | Plays |
-----+-------+-------------------------------
00   | 0     |
...
08   | 2     | ##############################
...

Day | Plays |
----+-------+---...
Mon | 1     | ...
```

Hours are UTC (subtract/add your offset), and GDPR timestamps mark *end* of play, so hours are
approximate.

### `milestones` — round numbers and anniversaries

```
> spotifyer milestones
Total plays:   8
Next up:       1,000  (992 plays to go)
Data span:     1.4 years  (2024-02-10 -> 2025-07-04)
Artists:       5

Anniversaries (within a week)
  (none this week)
```

Anniversaries list artists whose first-heard date falls within ±7 days of today, e.g.
"AnniversaryBand — 11 years".

## Data management

### `import` — load a Spotify GDPR export

```
> spotifyer import "C:\path\to\my_spotify_data.zip"
Importing C:\path\to\my_spotify_data.zip ...
Files processed:   1
Records read:      11
Skipped podcasts:  1
Skipped no-artist: 1
Inserted plays:    8
Deduped plays:     1
```

Accepts the zip straight from Spotify, an extracted folder, or a single
`Streaming_History_Audio_*.json`. Fully idempotent — re-running an import (or importing
overlapping exports) just counts dedupes; if it fails midway, run it again. `--dry-run` parses
and counts locally without sending anything.

### `enrich` — backfill genres from MusicBrainz

Fetches genres for artists that haven't been checked yet, matched by artist **name** via the
free MusicBrainz API — no login needed, and it covers GDPR-only artists that never got a
Spotify id. (Spotify's own genres field returns empty arrays for 2026-era apps, so
MusicBrainz is the source.)

```
> spotifyer enrich
Processed:      5  (matched genres: 5, no match: 0)
Genre coverage: 6/7 artists (85.7%)
```

Each artist costs two rate-limited requests (~2 s), so the server processes capped rounds
(50 artists ≈ 2 minutes each — expect the CLI to sit quietly that long between progress
lines) and the CLI loops them until nothing is pending. A multi-thousand-artist backlog
takes hours, but you can Ctrl+C any time: progress is saved per artist and the next run
resumes exactly where it stopped. The same applies when MusicBrainz has a busy spell (it
503s under load): the round keeps its partial progress and a re-run continues. Check overall
progress anytime with the `Genres:` line in `spotifyer status`.

Matching is deliberately conservative (a near-perfect name match is required — wrong genres
are worse than none), so some artists end up "no match". `spotifyer enrich --refresh`
re-checks one capped round of those later.

### `export` — everything to a local file

```
> spotifyer export
  2024: 4 plays
  2025: 4 plays
Wrote 8 plays to spotifyer-export-20260807.json
```

`--format csv` writes CSV instead (Excel-ready); `--year 2024` limits to one year; `--output`
names the file. Doubles as a backup that's independent of Spotify's GDPR process.

## Output formats

Every query command takes `--format table|json|csv` (default `table`).

```
> spotifyer top --year 2025 --limit 2 --format json
{
  "year": 2025,
  "month": null,
  "by": "plays",
  "minutesApproxWarning": false,
  "artists": [
    { "name": "Khruangbin", "playCount": 2, "minutes": 7, "apiPlayCount": 0 },
    ...
  ]
}
```

`json` is the raw API response (pipe to `jq`); `csv` is plain rows — multi-section commands
like `wrapped` separate sections with a blank line and a `# Section name` comment row:

```
> spotifyer wrapped --year 2025 --format csv
# Wrapped 2025
Metric,Value
TotalPlays,4
...

# Plays by month
Month,Plays
Jan,1
...
```

## Report

### `report` — a shareable year-in-review page

```
> spotifyer report --year 2025
Fetching 2025 analytics ...
Wrote spotifyer-report-2025.html  (4 plays, 3 top artists, 4 genres)
Open it in any browser - the file is fully self-contained.
```

One HTML file, no external requests, works offline, light/dark follows your OS. Sections:
hero play count + stat tiles (minutes, artists incl. new-this-year, tracks, skip rate), plays
by month, top artists and tracks, top genres (with the coverage note), the listening clock
(hour + weekday), and all-time milestones with this week's artist anniversaries. Hover any
bar for exact numbers. Run `spotifyer enrich` first if the genre section is missing.

`--output <file>` names the file (default `spotifyer-report-<year>.html`).

## Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| `403 (Site Disabled)` | The function app is stopped: `az functionapp start -g rg-spotifyer-prod -n <app>` |
| `401 (Unauthorized)` | Key missing or wrong: `spotifyer config` shows what's in effect; re-run `config set-key` (keys can be rotated in Azure anytime) |
| `Could not reach the Spotifyer API` | Wrong URL or nothing listening — `spotifyer config` shows the resolved URL and its source; locally, is `func start`/Aspire running? |
| `No artist matching '...'` | Spelling — check `spotifyer top --year <y>` for the exact name |
| Sync inserts 0 plays | Normal if nothing was played since the cursor; `status` shows the last-sync time |
| Import seems stuck | Big exports take a while (batches of 500 plays); interrupting is safe — re-run to resume |
