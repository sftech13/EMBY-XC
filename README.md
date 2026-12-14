<p align="center">
  <img src="logo.png" width="240" alt="XC2EMBY" />
</p>

<h1 align="center">XC2EMBY</h1>

<p align="center">
  An Emby Server plugin that connects directly to any Xtream-compatible IPTV provider.<br/>
  Live TV with guide data, background codec detection, VOD movie/documentary sync, and TV/docu-series sync — all from one config page.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Emby-4.8%2B-52B54B?style=flat-square&logo=emby" alt="Emby 4.8+" />
  <img src="https://img.shields.io/badge/.NET-Standard%202.0-512BD4?style=flat-square" alt=".NET Standard 2.0" />
  <img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License" />
</p>

---

## Table of Contents

- [Features Overview](#features-overview)
- [Installation](#installation)
- [Configuration Guide](#configuration-guide)
  - [Settings Tab](#settings-tab)
  - [Live TV Tab](#live-tv-tab)
  - [Movies Tab](#movies-tab)
  - [Documentary Tab](#documentary-tab)
  - [TV Shows Tab](#tv-shows-tab)
  - [Docu Series Tab](#docu-series-tab)
- [Dashboard](#dashboard)
- [Auto-Sync](#auto-sync)
- [Channel Name Cleaning](#channel-name-cleaning)
- [Codec Detection & OSD Display](#codec-detection--osd-display)
- [Folder Modes](#folder-modes)
- [Metadata & NFO Files](#metadata--nfo-files)
- [Local Media Filtering](#local-media-filtering)
- [Orphan Cleanup](#orphan-cleanup)
- [Update Checker](#update-checker)
- [Development & Releases](#development--releases)
- [Configuration Reference](#configuration-reference)
- [Credits](#credits)

---

## Features Overview

> Current release: **v1.1.157** — see [CHANGELOG.md](CHANGELOG.md) for full version history.

### Live TV
- Registers as a native Emby tuner host — channels appear in Live TV just like any other tuner
- Fetches channel list from Xtream `get_live_streams` API with a 6-hour warm cache and background refresh
- Supports `ts` (MPEG-TS) and `m3u8` (HLS) stream output formats
- Shared MPEG-TS relay enabled by default, including server-side remux/transcode inputs through Emby's existing local-only LiveStreamFiles endpoint. One shared provider playback connection per channel; no extra listener, disk timeshift buffer or forced video encoding. Advanced provider-direct playback remains an opt-out.
- Optional per-channel adaptive HLS fallback after confirmed upstream read stalls in provider-direct mode only. Ordinary playback stops never change transport, and recommended shared mode keeps MPEG-TS instead of silently selecting unshared provider HLS.
- MPEG-TS fan-out shares one upstream connection with bounded 64 MiB response queues. A sole response naturally backpressures the upstream. If another response joins while the older queue is full, the new response receives the pending chunk first and the older queue gets a fixed two-second drain window; persistent shared slow writers are still disconnected. Repeated joins cannot renew that budget until the backlog drains to half capacity or less. Healthy viewers can briefly pause during this bounded handoff; this is not a larger buffer or a guarantee against an indefinitely stalled client.
- Fan-out diagnostics correlate `responseConsumer`, stream `instance` and `sink` (`pipe` or `stream`), with queue age/bytes and separate dequeue/completed-write counters. A dequeue is not proof that the downstream writer finished. These IDs identify HTTP response writers, not devices or users. Handoff/drop/leave events include diagnostics, and suspect queues are sampled at most once per 30 seconds without logging playback URLs or credentials.
- Optional **direct play** — clients connect straight to the Xtream URL, bypassing Emby's transcoder entirely
- Filters channels by category and optionally excludes adult content
- Optionally adds category names as M3U `group-title` tags
- Optional guide refresh action clears cached channel logos so Emby can re-fetch current artwork

### Guide Data (EPG)
- Registered as a native Emby `IListingsProvider` — guide data flows through Emby's standard Live TV pipeline
- Three guide modes: **Xtream server** XMLTV, **custom XMLTV URL**, or **disabled**
- Forward-only XMLTV parsing with a compact selected-channel/configured-window cache and configurable TTL
- Full XMLTV field passthrough: sub-title, categories, production year, content rating, icon/poster, live/new/repeat/premiere flags, and season/episode numbers (xmltv_ns or onscreen format)
- Each program gets a unique `ShowId` scoped to its channel, preventing Emby from showing irrelevant "Other Showings" across unrelated channels

### Codec Detection & OSD Display
- Runs `ffprobe` in the background on first tune to detect video codec, resolution, and audio codec
- Results cached per stream (persisted across restarts, 30-day TTL)
- On subsequent tunes, Emby skips its own probe entirely — codec and resolution appear in the player OSD immediately
- Video display: `H264 1080p`, `HEVC 4K`, etc. Audio display: `AC3 5.1`, `AAC stereo`, etc.

### VOD Movies
- Syncs Xtream VOD catalog into `.strm` files for Emby library scanning
- Optional **Prefer Complete VOD Catalog** under **Settings → Sync Behavior** fetches one fresh VOD catalog per Movies/Documentaries sync and filters selected categories locally. This can avoid slow category endpoints on providers such as IPTVBoss. It defaults off and respects cross-listed `category_ids` membership and folder priority. When selected categories are absent from an otherwise valid catalog, only those categories are queried separately; an explicit empty array confirms an empty category, while failed or invalid verification aborts before any file changes. Ambiguous membership still falls back to category requests. Empty/invalid complete responses abort safely; downloads can be larger and no extra VOD catalog cache is retained between syncs.
- Two folder layout modes in the UI: single folder or custom multi-folder category mapping
- Normalized URL change detection — existing `.strm` files are read and rewritten only when their effective URL changes
- Optional **Skip Local Media** filter skips XC items already present in your Emby library
- Optional TMDb folder naming (`Movie Title [tmdbid=123]`) with fallback lookup through Emby
- Optional Kodi-compatible `.nfo` sidecar files
- **Stop Sync** can cancel an active STRM write
- One-click deletion of all synced content from the Movies tab

### Documentary Movies
- Uses the same VOD movie sync engine as Movies, with its own enable switch, category selection, folder mappings, root folder, delete action, and delta timestamp
- Lets you dedicate documentary provider groups to a separate Emby library path such as `Documentaries`

### TV Shows
- Syncs Xtream series into `Show/Season XX/Episode.strm` folder structure
- Same folder modes as movies, plus TVDb/TMDb folder naming
- Episode hashes retain provider delta state, while every local episode URL is verified before any write
- TVDb ID manual overrides per series name
- Optional TVDb and TMDB fallback lookups through Emby's provider stack
- Optional `tvshow.nfo` and per-episode `.nfo` sidecar files with real stream details (codec, resolution, audio) from the provider — prevents Emby from probing STRM episode streams
- **Stop Sync** can cancel an active STRM write

### Docu Series
- Uses the same series sync engine as TV Shows, with separate enable switch, category selection, folder mappings, root folder, delete action, delta timestamp, and episode hash cache
- Lets documentary series live in their own root folder such as `Docu Series`

### Dashboard & Administration
- Built-in dashboard: sync history (last 10 runs), live progress, library stats, auto-sync schedule
- Quick actions for guide refresh, enabled-library sync, and sanitized log download
- Real-time progress bars for running syncs
- Retry failed items from the last sync
- Sanitized log download (credentials redacted)
- Config page uses Emby's active theme accent color throughout — adapts automatically when you change your Emby theme

---

## Installation

### Step 1 - Get the DLL

**Option A: Download a release**

Download `XC2EMBY.Plugin.dll` from the [latest release](../../releases/latest). Only the DLL is needed.

**Option B: Build from source**

Requires .NET SDK 8.0+. The plugin targets .NET Standard 2.0 for Emby compatibility.

```bash
git clone https://github.com/sftech13/EMBY-XC.git
cd EMBY-XC
dotnet build Emby.Xtream.Plugin/Emby.Xtream.Plugin.csproj -c Release
# Output: artifacts/bin/Release/netstandard2.0/XC2EMBY.Plugin.dll
```

For a deployable release-style build:

```bash
dotnet publish Emby.Xtream.Plugin/Emby.Xtream.Plugin.csproj -c Release -o artifacts/publish --no-self-contained
# Output: artifacts/publish/XC2EMBY.Plugin.dll
```

### Step 2 - Install

Copy the DLL to your Emby plugins directory and restart Emby.

**Linux (systemd)**
```bash
sudo cp XC2EMBY.Plugin.dll /var/lib/emby/plugins/
sudo systemctl restart emby-server
```

**Docker**
```bash
docker cp XC2EMBY.Plugin.dll emby:/config/plugins/
docker restart emby
```

### Step 3 - Open the Config Page

Go to **Emby Dashboard → Plugins → XC2EMBY** to open the configuration page.

### Updating

Download the new DLL from [Releases](../../releases/latest), replace the existing file, and restart Emby. Or use the built-in **Update Checker** on the Dashboard tab.

---

## Configuration Guide

The config page tabs are ordered as: **Dashboard**, **Live TV**, **Movies**, **Documentary**, **TV Shows**, **Docu Series**, and **Settings**.

---

### Settings Tab

![Settings](docs/settings.png)

#### Xtream Connection

| Field | Description |
|---|---|
| Server URL | Full URL to your Xtream server, e.g. `http://server.example.com:8080` |
| Username | Your Xtream account username |
| Password | Your Xtream account password |
| HTTP User-Agent | Optional provider-required header under **Connection Troubleshooting** |

Click **Test Connection** to verify provider account access using the URL, credentials and User-Agent currently in the form. This does not test media playback.

#### STRM Library Path

The base directory where Movies, Documentaries, TV Shows, and Docu Series folders will be created. Fresh installs use `xc2emby-strm` under Emby's program data directory. Existing roots are not moved. Pick a different writable folder if you want generated files on another drive or volume.

Use **Browse** to navigate the server filesystem. The write check applies to the STRM root only; it does not verify the permissions of every library destination.

Folder fields can be either:
- a folder name under the STRM library root, such as `Movies`
- a full absolute path, such as `/media/Movies`

Orphan preview can resolve a separate absolute destination. Keep managed library roots non-overlapping so a staged file can be assigned to exactly one library for deletion.

#### File Cleanup and Advanced Settings

- **File Cleanup** shows whether orphan cleanup is off, staged for preview, or automatic. A threshold of **0%** disables the percentage cap, not the other ownership and provider-data safeguards. **Prefer Local Copies** can remove plugin-owned duplicate STRMs independently of orphan cleanup; it does not remove the local media.
- **Advanced Sync Performance** contains metadata cache reuse, sync parallelism, and complete VOD catalog fetching. Unchanged STRM URLs are not rewritten even when metadata reuse is off.
- **Advanced Metadata** contains optional folder-name IDs, fallback lookups and overrides. Changing ID naming can create new folders; review what the next sync generates before cleaning old paths. NFO writing remains independent.

EPG settings are on the [Live TV tab](#live-tv-tab).

#### Channel Name Cleaning

Optional cleaning applied to all live channel names. See [Channel Name Cleaning](#channel-name-cleaning) for what it removes.

---

### Live TV Tab

![Live TV](docs/LiveTV.png)

#### Enable Live TV

Master toggle for the Xtream tuner host. When disabled, no channels appear in Emby Live TV.

#### Stream Format

- **ts** — MPEG-TS. Best hardware compatibility, recommended for most setups.
- **m3u8** — HLS. Use if your client or network works better with adaptive streaming.

#### Shared MPEG-TS Relay (Recommended)

Enabled by default for new and existing configurations. For MPEG-TS, native direct streaming and FFmpeg remux/transcode sessions consume the same bounded fan-out feed. FFmpeg receives Emby's local-only LiveStreamFiles URL on the server's configured HTTP port/base path; only the producer retains the provider URL. Opening the stream remains deferred, so cached codec data and first-tune probing behavior are unchanged. There is no new proxy listener or disk buffer.

Compatible clients receive original codecs without forced video encoding, but all shared playback traverses Emby and uses its server bandwidth and normal streaming/remux permissions. Different channels still need separate provider playback connections; short metadata probes remain separate requests. Existing 64 MiB queues, the bounded two-second handoff and cancellation/recording safeguards remain in effect.

#### Provider Direct Play

Advanced option: disable shared MPEG-TS relay to allow compatible clients to connect directly to provider URLs. This can bypass server relay overhead but cannot guarantee shared provider connections. When direct play is disabled Emby relays, remuxes or transcodes according to client capabilities. Explicit HLS output keeps the existing HLS behavior and is not sent through the continuous-byte MPEG-TS relay.

#### Adaptive HLS Fallback

Under **Advanced Playback**, default off and available only for MPEG-TS with shared relay disabled. Three confirmed 15-second upstream read stalls on the same actively watched channel within five minutes can activate an override. A confirmed stall means the read watchdog fired while the upstream producer was still active; normal playback stops, channel changes, backpressure and shutdown cancellation never count.

The override applies on the **next tune**, defaults to 60 minutes, and does not restart current viewers or affect other channels. Because this is an upstream-channel failure it can affect new viewers of that channel; it is not a per-device preference. Provider HLS must actually work: FFmpeg's independent HLS requests/403s are not observed by the MPEG-TS copier. Recommended shared relay mode therefore ignores these overrides entirely rather than risking unshared, unsupported HLS. An explicit HLS format selection is still honored. Restarting clears in-memory overrides.

Optional Linux journal forwarding and lock-aware BOSS recovery integrations are documented in [contrib/monitoring](contrib/monitoring/README.md). These companions are installed separately from the plugin and are not required for per-channel HLS fallback.

#### Category Filtering

Choose **All categories** for the full lineup or **Selected categories** to expose only checked categories to Emby. Use **Refresh Categories** to fetch the current list and **Show excluded only** to find unchecked groups. These are server-wide lineup settings, separate from each viewer’s guide filters. All mode retains your saved picks for later.

Existing nonempty selections become Selected mode; an existing empty list stays All mode. Selected categories that temporarily disappear are remembered and automatically checked again when the same category ID returns. Unchecked categories remain excluded, even if none of the selected categories are available. Clearing every selection in Selected mode exposes no channels after the guide refresh, rather than re-enabling the entire lineup.

- **Include Adult Channels** — includes channels your provider has flagged as adult content
- **Include Group-Title in M3U** — adds the `group-title="Category Name"` tag to M3U entries, useful for external M3U clients

**Channel & Guide Cache Age** controls how long XC2EMBY can reuse cached data; it does not schedule Emby’s guide refresh or VOD syncs.

#### Troubleshooting

- **Refresh Channels & Guide** — invalidates XC2EMBY channel/guide caches and asks Emby to refresh guide data.
- **Clear Codec Cache** — removes all background-probed codec entries. Every channel will be re-probed on next tune. Use this if codec info appears wrong or stale.
- **Clear Channel Logo Cache on Guide Refresh** — when enabled, guide refresh deletes cached Live TV channel images so Emby can re-fetch current logos.

---

### Movies Tab

#### Enable Movies

Enables VOD movie sync to `.strm` files.

#### Folder Mode

Two modes control how movies are organized on disk. See [Folder Modes](#folder-modes) for a full explanation with examples.

#### Category Selection

In Single Folder mode, choose **All categories** or **Selected categories only**. An empty explicit selection skips the sync. Existing settings without a mode retain their old behavior: no saved IDs means all categories, and saved IDs mean selected categories.

**Refresh Categories** uses the saved provider connection without saving the form or changing schedules. Selected category IDs and folder assignments survive a temporary omission by the provider. Use search, **Select All**, or **Deselect All** to adjust the list, then save before syncing.

#### Metadata Options

| Option | Description |
|---|---|
| TMDB Folder Naming | Appends `[tmdbid=12345]` to movie folder names for Emby metadata matching |
| TMDB Fallback Lookup | When a movie has no TMDB ID from the provider, queries Emby's TheMovieDb provider to find one (slower) |
| Write NFO Files | Creates provider-backed Kodi-compatible movie NFOs; IDs are retained even when ID folder naming is off, and optional codec data is included when supplied |
| Skip Local Media | Skips XC movies already present in your Emby library, matching by TMDB ID first and normalized title/year fallback |

#### Content Name Cleaning

Optional cleaning applied to movie titles before they are used as folder and file names. See [Content Name Cleaning](#content-name-cleaning).

#### Sync Controls

- **Sync Now** — runs the movie sync, writes needed files, updates the delta sync timestamp, and runs orphan cleanup if enabled.
- **Stop This Sync** — cancels only the active sync for the library on this tab. The current file operation may finish before the sync stops. Cancel queued scheduled tasks in Emby's Scheduled Tasks.

---

### Documentary Tab

Identical layout to the Movies tab, but stores its own VOD category selection, folder mappings, sync timestamp, and output root. Use this for movie-style documentary categories that should land in a dedicated documentary library.

When **Settings → Split Documentary Libraries by Genre** is enabled, Documentaries and Docu Series show the source categories inherited from Movies and TV Shows, respectively. Each library still uses its own output root and folder mappings. Documentary movie sync queries and caches `get_vod_info` metadata and writes only genres containing `Documentary` here. Movies excludes those titles. If a detail request fails or has no genre, the title remains safely in Movies.

---

### TV Shows Tab

Identical layout to the Movies tab with these additions:

Select at least one series category before syncing. An empty TV Shows category selection is treated as a configuration error and the sync is safely skipped, preventing an accidental full-catalog request.

#### Series-Specific Metadata Options

| Option | Description |
|---|---|
| Series ID Folder Naming | Appends `[tvdbid=12345]` or `[tmdbid=12345]` to series folder names |
| TVDb Fallback Lookup | Queries Emby's TheTVDB provider to find TVDb IDs for series missing one |
| TVDb ID Overrides | Manual per-series overrides in `SeriesName=12345` format, one per line. Takes priority over all automatic lookups. |
| Write NFO Files | Creates show and episode NFOs with provider metadata plus optional codec stream details |

**Folder naming priority (when Series ID Folder Naming is on):**
1. Manual TVDb override (from the overrides text area)
2. Provider-supplied TMDB ID
3. Auto TVDb lookup (if fallback lookup enabled)
4. Plain title (no ID found)

---

### Docu Series Tab

Identical layout to the TV Shows tab, but stores its own series category selection, folder mappings, sync timestamp, episode hash cache, and output root. Use this for documentary series categories that should land in a dedicated docu-series library.

Docu Series also requires at least one selected category. An empty selection safely skips the sync.

When genre routing is enabled, Docu Series uses the TV Shows category selection and receives catalog genres containing `Documentary` or `Reality`. TV Shows excludes those records. A missing genre remains in TV Shows.

---

## Dashboard

![Dashboard](docs/Dashboard.png)

The Dashboard tab gives a live view of the plugin state.

### Last Sync Card

Shows the most recent sync run: timestamp, success/failed status badge, and a breakdown of totals — movies added, episodes added, skipped, deleted, and failed.

### Sync History Table

The last 10 sync runs with timestamps, counts, and status. Useful for seeing trends over time.

### Library Stats

Live counts fetched from the filesystem:
- Movie folders and total movie `.strm` files
- Series folders, season folders, and total episode `.strm` files
- Live TV channel count (from the channel cache)

### Sync Progress and History

During Movies/Documentaries syncs, **Preparing movie/documentary metadata** reports how many provider records have been prepared before the writing pass. This counter is separate from completed STRM writes, so metadata preparation can show useful progress without reporting files as already written. **Scanning Emby library** is shown only while collecting the local-media lookup data. Emby's overall task percentage reserves progress for each stage; the plugin's progress bar shows the current stage's progress.

Failed rows in **Sync History** include expandable, redacted failure details. A catalog timeout can fail a sync before any item writes begin, so **0 item failures** does not mean the sync succeeded. Older records without saved reasons are identified explicitly rather than guessing their cause.

### Auto-Sync Status

Shows whether auto-sync is enabled and when the next run is scheduled. See [Auto-Sync](#auto-sync).

### Controls

| Button | Action |
|---|---|
| Sync Enabled Libraries | Runs enabled Movies, Documentaries, TV Shows, and Docu Series syncs in sequence |
| Retry Failed | Re-runs only the items that failed during the last sync |
| Clear Failed Items | Clears the failed item list without retrying |
| Clear History | Clears stored sync history |
| Download Logs | Downloads a sanitized copy of the Emby log file with credentials redacted |

---

## Auto-Sync

Enables scheduled sync runs without manual intervention.

### How It Works

Auto-sync uses Emby's built-in scheduled task system. Each content type — Movies, Documentaries, TV Shows, and Docu Series — is registered as a separate Emby scheduled task and appears under **Dashboard → Scheduled Tasks** in Emby. From there you can adjust the trigger time or run the task manually.

At install, the tasks register default daily triggers staggered starting at 03:00. Movies and Documentaries share one execution slot; TV Shows and Docu Series share another. If a paired sync is still running at the next task's scheduled time, the later task waits rather than being skipped. The two pairs remain independent, and waiting jobs do not increase the configured per-sync parallelism.

While waiting, Emby's scheduled task remains running at 0%, and the server log records that the job is queued. Canceling that scheduled task cancels only its wait, not the active paired sync. Emby's task time limit includes the waiting period. Queued work is in memory only: a server restart or task cancellation does not persist a backlog for replay.

If **Auto-Sync Enabled** is off, scheduled task runs exit without syncing. After a wait, each job reads the latest configuration and checks its enable flags and provider-health status again before fetching content. Existing category, genre-routing, smart-skip, and orphan-deletion safeguards still apply.

### Modes

Saving the plugin settings updates XC2EMBY’s Emby scheduled-task triggers. The dashboard’s next-run display is an estimate; use Emby Scheduled Tasks for the actual saved triggers.

**Interval mode** — each task receives the configured interval. The dashboard estimates the next sync as `lastSyncEndTime + intervalHours`.

**Daily mode** — the configured server-local time is the base for Movies. Documentaries, TV Shows and Docu Series have offsets of 30, 60 and 90 minutes respectively, wrapping at midnight. The Settings preview shows the scheduled times for enabled libraries before saving, not actual start times if a task needs to wait.

### Settings

| Setting | Default | Description |
|---|---|---|
| Auto-Sync Enabled | Off | Master enable — tasks exit immediately if off |
| Mode | interval | `interval` or `daily` |
| Interval (hours) | 24 | Hours between runs (interval mode only, 1–168) |
| Daily Base Time | 03:00 | HH:mm in server local time before the per-library offsets (daily mode only) |

Auto-sync only runs the sync types that are individually enabled: Movies, Documentaries, TV Shows, and Docu Series. It uses the same parallelism, orphan cleanup, smart-skip, and local-media filter settings as manual syncs.

---

## Channel Name Cleaning

When **Enable Channel Name Cleaning** is on, the following transformations are applied to every live channel name (in order):

1. **User-defined terms** — case-insensitive removal of each term listed in the custom remove terms box
2. **Country prefix** — removes leading `UK: `, `US| `, `DE - ` style prefixes (two-letter country code + separator)
3. **Quality separators** — replaces `| HD |` style inline separators with a space
4. **Bracketed tags** — removes `[HD]`, `(FHD)`, `[HEVC]`, `(H.264)`, etc.
5. **Inline codec labels** — removes bare `HEVC`, `H.264`, `VP9`, `AV1`
6. **Resolution suffixes** — removes trailing `1080p`, `720i`, `4K`
7. **Trailing quality tags** — removes trailing ` HD`, ` UHD`, ` 4K`
8. **Pipe cleanup** — removes leading/trailing pipes
9. **Whitespace normalization** — collapses multiple spaces, trims

**Examples:**

| Before | After |
|---|---|
| `UK: Sky Sports HD \| FHD` | `Sky Sports` |
| `┃EN┃ HBO \| 1080p` | `HBO` |
| `US - ESPN 720p (HEVC)` | `ESPN` |
| `[DE] Bundesliga HD` | `Bundesliga` |

Custom remove terms (one per line in the Settings tab) are applied first, before the automatic patterns.

---

## Content Name Cleaning

When **Enable Content Name Cleaning** is on, movie and series titles are cleaned before being used as folder and file names.

This removes box-style country code prefixes that providers embed in titles:

- Unicode box characters: `┃UK┃ Movie Title` → `Movie Title`
- Pipe-delimited: `|EN| Movie Title` → `Movie Title`
- Dash-prefix: `EN - Movie Title` → `Movie Title` (exactly two uppercase letters followed by ` - `)

Custom remove terms (one per line in the Movies/Series tab) are also applied.

---

## Codec Detection & OSD Display

On the first tune of an uncached channel, the plugin starts one shared `ffprobe` process and waits up to five seconds for its result before returning media information to Emby. This lets Emby choose the correct playback path for HEVC/EAC3 and avoids using the client's maximum bitrate as an unknown H.264 remux target. If the bounded wait expires, playback continues with fallback metadata while the same probe finishes in the background.

When the probe completes (up to 15 seconds), the result is cached:

| Cached Field | Example |
|---|---|
| Video codec | `h264`, `hevc` |
| Video resolution | `1920 × 1080` |
| Video frame rate | `59.94 fps` |
| Observed source bitrate | `6.03 Mbps` |
| Audio codec | `ac3`, `aac` |
| Audio channels | `6` (5.1) |
| Audio language | `eng` |

On **subsequent tunes**, Emby uses the cached data immediately and skips its own probe entirely. The player OSD displays:

- **Video:** `H264 1080p`, `HEVC 4K`, `MPEG2 720p`, etc.
- **Audio:** `AC3 5.1`, `AAC stereo`, `EAC3 7.1`, etc.

The cache persists across Emby restarts (stored in the plugin config file). Entries expire after 30 days and are automatically re-probed on next tune.

**ffprobe search order:**
1. Emby's configured FFprobe executable, then beside its configured FFmpeg.
2. Emby's system directory and its sibling `bin` directory.
3. Standard Linux package/system locations.
4. The Emby process's PATH.

Windows discovery looks for `ffprobe.exe`. If XC2EMBY cannot find FFprobe, it leaves automatic codec and caption detection to the available playback fallback. Use **Clear Codec Cache** to retry discovery after making FFprobe available.

Use **Clear Codec Cache** on the Live TV tab to force fresh probes for all channels.

---

## Folder Modes

Movies, Documentaries, TV Shows, and Docu Series support two folder layout modes in the UI.

The configuration reader still accepts the older internal value `multiple` for compatibility, but the current config page uses **Single Folder** and **Multiple Folders** only. The Multiple Folders card stores custom per-folder category assignments.

### Single Folder

All content in one folder under Movies or TV Shows:

```
{StrmLibraryPath}/
  Movies/
    Movie Title (2023)/
      Movie Title (2023).strm
  TV Shows/
    Series Name/
      Season 01/
        Series Name - S01E01 - Episode Title.strm
```

### Multiple Folders

You define which categories go into which folder. Enter mappings in the text area:

```
# Lines starting with # are comments
English Movies=1001,1002,1003
4K Content=2001,2002
Foreign=3001,3002,3003
```

Each line: `FolderName=CategoryId1,CategoryId2,...`

In the UI this is managed with **+ Add Folder** and category checkboxes after **Refresh Categories**. The last assignment wins if the same category is assigned to multiple folders. Categories not mapped to any folder are skipped. If no folders/mappings are defined while Multiple Folders is active, the sync aborts with a configuration error rather than silently doing nothing.

Result:
```
{StrmLibraryPath}/
  Movies/
    English Movies/
      Movie Title (2023)/
        Movie Title (2023).strm
    4K Content/
      ...
```

---

## Metadata & NFO Files

### TMDb Folder Naming (Movies)

When enabled, movie folder names include the TMDb ID:

```
The Dark Knight (2008) [tmdbid=155]/
  The Dark Knight (2008) [tmdbid=155].strm
```

Emby uses this to match the folder to the correct metadata entry without ambiguity. TMDB IDs are sourced from:
1. The provider's `tmdb_id` field (if present)
2. **TMDB Fallback Lookup** — queries Emby's TheMovieDb provider (slower, runs during sync)
3. Falls back to plain title if no ID found

### Series ID Folder Naming (Series)

Same concept for series, using TVDb or TMDB IDs:

```
Breaking Bad [tvdbid=81189]/
  Season 01/
    Breaking Bad - S01E01 - Pilot.strm
```

ID priority: manual override → provider TMDB → auto TVDb lookup → plain name.

### TVDb ID Overrides (Series)

For series where automatic lookup fails or gives the wrong result, enter manual overrides in the Series tab:

```
Breaking Bad=81189
The Wire=79126
# format: Series Name=TVDbId
```

These take priority over all automatic lookups.

### NFO Sidecar Files

When **Write NFO Files** is enabled, XC2EMBY creates Kodi-compatible XML sidecars from the provider metadata. A metadata ID is helpful but no longer required: movies, shows, and episodes still receive descriptive NFOs when the provider omits an external ID.

Missing NFOs are backfilled on the next applicable sync without rewriting an unchanged STRM. XC2EMBY tracks its own last-generated metadata per NFO, independently of Emby's saved file. Changing one episode or adding a new sibling does not regenerate every episode NFO. Formatting changes, reordered XML, and metadata added by Emby do not count as provider changes.

On the first encounter after upgrading, an existing valid NFO is **adopted without rewriting it**. Thereafter, a three-way merge updates a provider field only when its current value still matches XC2EMBY's previous value. Emby/manual edits win conflicts; additional IDs, artwork, custom XML, measured media streams, locked fields, and intentional field removals are preserved. Collections are additive and missing provider values never erase existing metadata. Missing NFOs are created normally. Malformed, oversized, wrong-root and locked files are preserved rather than replaced; repair malformed files manually.

Ownership journals live under Emby's application data directory at `xc2emby/nfo-ownership-v1`, **not alongside media**. A bounded journal is loaded only for the active movie/series and atomically saved once after changes; unchanged runs do not rewrite it. Journals are scoped to the provider/account and destination, are separate from expiring provider-detail caches, and must not be cleared to force a metadata refresh. Lost/corrupt/unwritable journals fall back to conservative adoption, not bulk NFO replacement. This change does not disable Emby's NFO saver or change orphan cleanup.

Provider video/audio fields are written as Kodi `streamdetails` when present. Both nested `video`/`audio` objects and common flattened codec fields are accepted. Codec data is optional and XC2EMBY does not probe every remote VOD stream merely to populate it.

**Movie NFO (`<Movie Folder Name>.nfo`):**
```xml
<movie>
  <title>The Dark Knight</title>
  <year>2008</year>
  <premiered>2008-07-16</premiered>
  <plot>...</plot>
  <genre>Drama</genre>
  <uniqueid type="tmdb" default="true">155</uniqueid>
</movie>
```

**TV Show NFO (`tvshow.nfo`):**
```xml
<tvshow>
  <title>Breaking Bad</title>
  <premiered>2008-01-20</premiered>
  <plot>...</plot>
  <uniqueid type="tvdb" default="true">81189</uniqueid>
</tvshow>
```

Episode sidecars include title, season/episode number, air date, plot, runtime, rating, artwork, and any provider codec details. Missing codec fields omit only `streamdetails`; they do not suppress the NFO.

### Specials and selective layout correction

Specials retain **Season 00**, and an explicit episode number zero remains **E00**. A positive per-episode season takes priority; when it is missing or zero, the season-map key supplies the season, including zero. Missing/invalid episode numbers fall back to one instead of inventing specials.

Upgrading performs a selective series-path check using the existing detail cache, without resetting sync watermarks or clearing caches. Ordinary episodes keep their filenames and timestamps. A corrected episode copies its existing NFO enrichment to the new path with corrected season/episode identity. Only ambiguous old cache entries that omitted an episode number need a fresh detail request. Old duplicate paths are removed only with **Cleanup Orphans**, within the safety threshold; **Preview** stages them instead. Deferred corrections remain tracked until a later eligible cleanup.

### Retrying failed items

**Retry Failed Items** uses the same catalog and file-writing pipelines as a normal sync, including documentary routing, configured folders, metadata IDs, local-media filtering and NFO ownership. It may revisit the selected catalog; it is not a second naming/layout implementation. Failed series IDs bypass cached-detail and filename-only skips individually, while unrelated cache entries stay reusable. The retry waits behind an active job in the same library pair and does **not** run automatic orphan deletion. Disabled libraries and failures that remain unavailable stay in the failed list.

Optional provider metadata accepts inconsistent scalar types without weakening required media IDs. Invalid media IDs, malformed catalog shapes and invalid supplied identity names continue to fail safely rather than become deletion evidence.

---

## Local Media Filtering

When **Skip Local Media** is enabled, the sync scans the current Emby library at the start of each run and builds lookup sets for existing movies, series, and episodes.

Matching order:
1. TMDB ID, when both the XC item and Emby library item have one
2. Normalized title with production year, such as `3 10 to yuma 2007`
3. Normalized title without year as a fallback

Years are preserved during matching to reduce false positives between remakes or same-name titles. For example, `3:10 to Yuma (1957)` and `3:10 to Yuma (2007)` are treated as different items when Emby has production years.

Items already under the plugin's own STRM library path are automatically excluded from the lookup set, so the filter only matches against non-STRM library content.

Skipped local matches are counted as `Skipped` in sync progress. Series episodes are checked individually against the current local library, including when their provider metadata comes from the series-detail cache.

### Series Detail Cache

With **Smart Skip Existing** enabled, TV Shows and Docu-Series can reuse valid details for unchanged catalog records without disabling **Skip Local Media**. Cached episode IDs, titles, metadata and codecs go through the normal writer and local-media checks, so newly local duplicates are removed and missing STRMs/NFOs can be restored without requesting unchanged series details again.

The first sync fills the cache. Changed catalog metadata, unreliable/missing `last_modified` timestamps, and expired/corrupt entries require fresh details. A due weekly file/catalog check can still reuse recently fetched, valid entries; it does not discard the cache just because the library-wide marker is old. A failed or empty fresh response invalidates old cached details and invokes the existing file-protection behavior; the cache never authorizes deletion or substitutes for playback validation.

A fully covered successful run anchors its verification checkpoint to the oldest actual detail-fetch time, including a cold-cache population completed before the old deadline was due. Reading a cached entry does not renew its timestamp or extend the original seven-day limit. Filename-only skips and partial detail coverage do not falsely mark a whole catalog newly verified. Existing cache files are compatible; no rebuild or cache reset is needed for this correction.

The cache lives under Emby's application data directory in `xc2emby/series-details-v1`, outside STRM libraries. Provider/account keys are hashed. Entries expire after seven days; maintenance after series runs removes old or excess files to a 2 GiB disk budget, with a 16 MiB per-entry limit. Entries are loaded individually, not retained as a complete in-memory episode catalog. Cache I/O failures fall back to normal requests. Logs report cache hits, fresh detail fetches and stores; weekly verification and cold-cache runs will still take longer.

---

### Movies and Documentaries Detail Cache

With **Smart Skip Existing** enabled, Movies and Documentaries share an on-demand provider-metadata cache under Emby's application data directory at `xc2emby/vod-details-v1`. It retains descriptions, IDs, genres and optional codec fields—not movie streams. The first run stores only details it already needs; it does not fetch full metadata for every movie just to populate a cache. Later runs can avoid repeated lookups for cross-listed records, missing NFOs and useful responses without genre.

VOD entries have a fixed **24-hour** freshness limit because the catalog's `added` field is not a reliable metadata-modification timestamp. Catalog identity changes (ID, title, added value, extension, artwork, rating or supplied TMDB ID), provider/account changes, corruption and expiry prevent reuse. A cached entry's original fetch time is never renewed on a hit. Expired/invalid entries are refreshed when consulted; already-known genre data can still serve records with no full cache entry and no other metadata lookup requirement.

The cache has an independent **1 GiB disk budget** and **2 MiB entry limit**, with old/excess files pruned after VOD syncs. Files are read individually, and cached classification metadata is not retained as a complete in-memory catalog. Disk errors fall back to ordinary provider requests. Empty or failed fresh responses are not cached; known same-title genre routing is preserved when a refresh is inconclusive. New valid genre information still updates routing normally.

Local-library checks, duplicate-path ownership and deletion thresholds still run. Unchanged STRM/NFO files are not rewritten, and existing series cache files are neither cleared nor migrated. Logs report VOD disk-cache hits, fresh detail fetches and entries stored. Fresh provider requests keep the configured sync parallelism and existing pacing.

## Orphan Cleanup

When **Cleanup Orphans** is enabled, the sync deletes `.strm` files that exist on disk but are no longer present in the provider's catalog.

With preview enabled, the Dashboard groups staged files by library. Review the paths and confirm the file count before deletion. If the staged list changes, review it again. **Dismiss Without Deleting** clears the preview and leaves files in place.

### Safety Threshold

To prevent accidental mass deletion (e.g., if a provider temporarily returns an empty catalog), a safety threshold blocks cleanup when too many files would be deleted:

- If orphans exceed **X%** of total `.strm` files **and** total files > 10 → cleanup is skipped with a warning
- Default threshold: **20%**
- Set to **0** to disable the safety check (always clean up regardless of percentage)

Empty parent directories are removed after file deletion.

Deletion also verifies the STRM belongs to the configured provider/account and remains under the managed root. Manual delete actions remove owned streams and associated sidecars rather than recursively deleting an entire mixed-content tree. Local media, foreign STRMs, unrelated sidecars and symbolic links are preserved. Standalone NFO-only directories with no ownership evidence are retained; a filename or `.nfo` extension alone does not prove the plugin wrote it. After endpoint/account changes, old URLs that cannot be proven owned may remain for review.

### Local Media Filter Interaction

When **Skip Local Media** is also enabled, STRMs for items matched against your local library are tracked separately. The orphan safety threshold only counts provider-missing orphans (items removed from the XC catalog) — locally-filtered STRMs are excluded from the ratio calculation and deleted independently. This prevents a first-run with a large local library from triggering the safety threshold.

### Smart Skip Interaction

Smart skip and orphan cleanup work together:
- Normalized URL comparison avoids re-writing files for unchanged items, including harmless URL formatting differences
- Orphan cleanup removes files for items that have been removed from the provider
- Both can be active simultaneously

When a completed Movies, Documentaries, TV Shows, or DocuSeries sync adds, changes, or deletes files, XC2EMBY queues one Emby library scan. Unchanged runs do not queue a scan. This is designed for generated libraries with Emby real-time monitoring disabled.

---

## Update Checker

The Dashboard tab includes a built-in update checker that queries GitHub releases.

- Checks the `sftech13/EMBY-XC` repository for new releases
- **Beta Channel** — when enabled, also checks pre-releases in addition to stable releases
- Shows available version, release notes link, and a one-click **Install Update** button
- Install downloads the new DLL and replaces the installed file atomically, then prompts for an Emby restart
- A notification banner is shown once per new version and suppressed after acknowledgement

---

## Development & Releases

Generated build files are kept out of the source tree:

| Purpose | Path |
|---|---|
| Normal build output | `artifacts/bin/<Configuration>/netstandard2.0/` |
| MSBuild intermediate files | `artifacts/obj/` |
| Release publish output | `artifacts/publish/` |

GitHub Actions compile-checks pushes to `main` and pull requests. A separate workflow builds releases when a version tag is pushed:

Local regression checks (test sources are not included in the plugin DLL):

```bash
dotnet run --project Emby.Xtream.Plugin.Tests/Emby.Xtream.Plugin.Tests.csproj -c Release
node Emby.Xtream.Plugin.Tests/dashboard-tests.cjs
python3 contrib/monitoring/test_monitoring.py
python3 contrib/safety/check_delete_sites.py
python3 contrib/safety/test_delete_mutations.py
```

The dashboard tests also run with `deno run --allow-read Emby.Xtream.Plugin.Tests/dashboard-tests.cjs` on hosts without Node.js.

CI and releases additionally compile against official Emby SDK packages **4.9.1.90** and **4.10.0.24-beta2**, then load the same shipping DLL against each SDK dependency set and verify interface implementations. The shipping SDK remains unchanged; the matrix is a compatibility check, not a requirement to run those exact server builds. Deletion mutation checks change only temporary source copies and require actual failing safety tests—not compile errors—to catch removed protections.

Release tags:

```bash
git tag v1.1.0-beta.1
git push origin v1.1.0-beta.1

git tag v1.1.0
git push origin v1.1.0
```

Use beta tags with letters, such as `v1.1.0-beta.1`, for test builds. Use plain numeric tags, such as `v1.1.0`, for releases. The release workflow publishes `artifacts/publish/XC2EMBY.Plugin.dll` and creates a published GitHub Release.

---

## Configuration Reference

Complete list of all configuration fields.

### Connection

| Field | Type | Default | Description |
|---|---|---|---|
| `BaseUrl` | string | `""` | Xtream server URL |
| `Username` | string | `""` | Xtream username |
| `Password` | string | `""` | Xtream password |
| `HttpUserAgent` | string | `""` | Custom User-Agent header |

### Live TV

| Field | Type | Default | Description |
|---|---|---|---|
| `EnableLiveTv` | bool | `true` | Enable/disable the tuner host |
| `LiveTvOutputFormat` | string | `"ts"` | `"ts"` or `"m3u8"` |
| `EnableSharedLiveTvRelay` | bool | `true` | Share MPEG-TS server playback through the bounded relay, including FFmpeg input; takes priority over provider-direct playback and automatic HLS |
| `EnableLiveTvDirectPlay` | bool | `true` | Allow provider-direct playback when shared MPEG-TS mode is off, or for explicit HLS |
| `EnableAdaptiveHlsFallback` | bool | `false` | Provider-direct mode only: temporarily use HLS after three confirmed upstream read stalls |
| `AdaptiveHlsOverrideMinutes` | int | `60` | Per-channel HLS override duration (5–1440 minutes) |
| `TunerCount` | int | `1` | Number of tuner instances Emby can use |
| `LiveCategoryMode` | string | legacy auto-detect | `all` or `selected`; absent mode infers from saved IDs |
| `SelectedLiveCategoryIds` | int[] | `[]` | Remembered Live TV category IDs; empty in explicit Selected mode exposes no channels |
| `IncludeAdultChannels` | bool | `false` | Include adult-flagged channels |
| `IncludeGroupTitleInM3U` | bool | `true` | Add `group-title` tags to M3U |
| `ExcludedLiveCategories` | string list | `[]` | Category names excluded from guide tag filtering |

### Guide / EPG

| Field | Type | Default | Description |
|---|---|---|---|
| `EpgSource` | enum | `XtreamServer` | `XtreamServer`, `CustomUrl`, or `Disabled` |
| `CustomEpgUrl` | string | `""` | Custom XMLTV endpoint URL |
| `EpgCacheMinutes` | int | `30` | XMLTV cache TTL in minutes |
| `EpgDaysToFetch` | int | `2` | Days ahead to fetch EPG data |
| `M3UCacheMinutes` | int | `15` | M3U cache TTL in minutes |

### Movies

| Field | Type | Default | Description |
|---|---|---|---|
| `SyncMovies` | bool | `false` | Enable movie sync |
| `StrmLibraryPath` | string | `xc2emby-strm` under Emby's program data directory | Base output path; existing paths are retained |
| `MovieRootFolderName` | string | `"Movies"` | Root folder name under `StrmLibraryPath` |
| `VodCategoryMode` | string | legacy auto-detect | `all` or `selected`; absent mode infers from saved IDs |
| `SelectedVodCategoryIds` | int[] | `[]` | VOD category IDs; explicit Selected with no IDs skips sync |
| `MovieFolderMode` | string | `"single"` | `"single"` or `"custom"` (`"multiple"` accepted for legacy configs) |
| `MovieFolderMappings` | string | `""` | Custom mappings (`FolderName=Cat1,Cat2`) |
| `EnableTmdbFolderNaming` | bool | `false` | Add `[tmdbid=...]` to movie folders |
| `EnableTmdbFallbackLookup` | bool | `false` | Look up missing TMDB IDs via Emby |

### Documentary Movies

| Field | Type | Default | Description |
|---|---|---|---|
| `SyncDocumentaries` | bool | `false` | Enable documentary movie sync |
| `DocumentaryRootFolderName` | string | `"Documentaries"` | Root folder name under `StrmLibraryPath` |
| `DocumentaryCategoryMode` | string | legacy auto-detect | `all` or `selected`; Movies scope takes precedence during genre routing |
| `SelectedDocumentaryCategoryIds` | int[] | `[]` | VOD categories to sync as documentaries |
| `DocumentaryFolderMode` | string | `"single"` | `"single"` or `"custom"` (`"multiple"` accepted for legacy configs) |
| `DocumentaryFolderMappings` | string | `""` | Custom mappings |
| `EnableGenreBasedLibraryRouting` | bool | `false` | Share the Movies/TV source selections and split Documentary/Reality content by provider genre |
| `VodGenreCacheJson` | string | `""` | Persistent, title-validated VOD genre cache populated from `get_vod_info` |

### TV Shows

| Field | Type | Default | Description |
|---|---|---|---|
| `SyncSeries` | bool | `false` | Enable series sync |
| `SeriesRootFolderName` | string | `"TV Shows"` | Root folder name under `StrmLibraryPath` |
| `SelectedSeriesCategoryIds` | int[] | `[]` | Series categories to sync (empty = sync safely skipped) |
| `SeriesFolderMode` | string | `"single"` | `"single"` or `"custom"` (`"multiple"` accepted for legacy configs) |
| `SeriesFolderMappings` | string | `""` | Custom mappings |
| `EnableSeriesIdFolderNaming` | bool | `false` | Add `[tvdbid=...]` or `[tmdbid=...]` to series folders |
| `EnableSeriesMetadataLookup` | bool | `false` | Look up missing TVDb IDs via Emby |
| `TvdbFolderIdOverrides` | string | `""` | Manual overrides (`SeriesName=12345`) |

### Docu Series

| Field | Type | Default | Description |
|---|---|---|---|
| `SyncDocuSeries` | bool | `false` | Enable documentary series sync |
| `DocuSeriesRootFolderName` | string | `"Docu Series"` | Root folder name under `StrmLibraryPath` |
| `SelectedDocuSeriesCategoryIds` | int[] | `[]` | Series categories to sync as docu series (empty = sync safely skipped) |
| `DocuSeriesFolderMode` | string | `"single"` | `"single"` or `"custom"` (`"multiple"` accepted for legacy configs) |
| `DocuSeriesFolderMappings` | string | `""` | Custom mappings |

### Shared Sync

| Field | Type | Default | Description |
|---|---|---|---|
| `EnableNfoFiles` | bool | `false` | Write `.nfo` sidecar files |
| `EnableContentNameCleaning` | bool | `false` | Clean box-style prefixes from titles |
| `ContentRemoveTerms` | string | `""` | Custom title terms to remove (one per line) |
| `SmartSkipExisting` | bool | `true` | Skip re-writing existing unchanged STRM files |
| `EnableLocalMediaFilter` | bool | `false` | Skip XC items already present in the Emby library |
| `SyncParallelism` | int | `3` | Max concurrent sync tasks (1–10) |
| `CleanupOrphans` | bool | `false` | Delete files removed from provider |
| `OrphanSafetyThreshold` | double | `0.20` | Max orphan % before skipping cleanup |

### Auto-Sync

| Field | Type | Default | Description |
|---|---|---|---|
| `AutoSyncEnabled` | bool | `false` | Enable scheduled auto-sync |
| `AutoSyncMode` | string | `"interval"` | `"interval"` or `"daily"` |
| `AutoSyncIntervalHours` | int | `24` | Hours between runs (1–168) |
| `AutoSyncDailyTime` | string | `"03:00"` | Daily run time in HH:mm (server local time) |

### Channel Name Cleaning

| Field | Type | Default | Description |
|---|---|---|---|
| `EnableChannelNameCleaning` | bool | `true` | Remove quality tags and prefixes from channel names |
| `ChannelRemoveTerms` | string | `""` | Custom channel name terms to remove (one per line) |

### Updates

| Field | Type | Default | Description |
|---|---|---|---|
| `UseBetaChannel` | bool | `false` | Include pre-releases in update check |

---

## Credits

XC2EMBY is a fork of the original work by [@firestaerter3](https://github.com/firestaerter3). The foundation, plugin architecture, and core Xtream integration concepts originated from that project. This fork has been extended and modified significantly from that base.

---

## License

MIT
