using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Monja;

internal sealed record CacheState(long Queued, long Uploading, long Errors, long Bytes, bool OutOfSpace)
{
    internal bool Idle => Queued == 0 && Uploading == 0 && Errors == 0;
}

internal sealed class Mount(Drive drive, AppLog log, string? displayName = null)
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly TaskCompletionSource<int> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Process? process;
    private int port;
    private bool mounted;
    private string Marker => Path.Combine(drive.CacheForEncoding, "owner.json");
    internal bool Alive => process is { HasExited: false };
    internal bool Mounted => Alive && mounted;
    internal string ActiveLetter => drive.Letter;
    internal string? ActiveAccount => drive.Local ? null : drive.Account;
    internal CacheState? Cache { get; private set; }
    internal JsonElement Transfers { get; private set; }
    internal JsonElement Queue { get; private set; }
    internal JsonElement Capacity { get; private set; }
    private int polls;

    internal static bool Occupied(string letter) => DriveInfo.GetDrives()
        .Any(d => d.Name.StartsWith(letter + ":", StringComparison.OrdinalIgnoreCase));

    private void CheckCacheOwner()
    {
        if (!File.Exists(Marker)) return;
        var owner = JsonSerializer.Deserialize<Owner>(File.ReadAllText(Marker)) ?? throw new UserError("CacheOwner");
        try
        {
            using var old = Process.GetProcessById(owner.Pid);
            if (old.StartTime.ToUniversalTime().Ticks == owner.Started && !old.HasExited)
                throw new UserError("CacheOwner");
        }
        catch (ArgumentException) { }
    }

    internal async Task Connect(string level)
    {
        if (!File.Exists(Rclone.Exe)) throw new UserError("MissingRclone");
        if (Rclone.WinFsp() is null) throw new UserError("MissingWinFsp");
        if (Occupied(drive.Letter)) throw new UserError("Occupied");
        if (!OneDriveEncoding.IsKnown(drive.EncodingMode)) throw new UserError("EnhancedEncodingUnsafe");
        CheckCacheOwner();
        string mountRemote = drive.EncodingMode == OneDriveEncoding.Enhanced
            ? await VerifyEnhancedTarget(bind: true) : drive.Remote;
        Directory.CreateDirectory(drive.CacheForEncoding);
        var flags = new List<string>
        {
            "rcd", "--rc-addr", "127.0.0.1:0", "--cache-dir", drive.CacheForEncoding,
            "--transfers", drive.Uploads.ToString(), "--bwlimit", drive.Bandwidth,
            "--log-level", level == "DEBUG" ? "DEBUG" : "INFO"
        };
        if (drive.EncodingMode == OneDriveEncoding.Enhanced)
            flags.AddRange(["--onedrive-encoding", OneDriveEncoding.EnhancedOptions]);
        var start = await Rclone.Configured(false, [.. flags]);
        start.Environment["RCLONE_RC_USER"] = "monja";
        start.Environment["RCLONE_RC_PASS"] = secret;
        var child = Process.Start(start) ?? throw new UserError("Failed");
        process = child;
        try
        {
            child.ErrorDataReceived += (_, e) => OnLog(e.Data);
            child.OutputDataReceived += (_, _) => { };
            child.BeginErrorReadLine();
            child.BeginOutputReadLine();
            Data.Write(Marker, JsonSerializer.SerializeToUtf8Bytes(new Owner(child.Id,
                child.StartTime.ToUniversalTime().Ticks)));
            port = await listening.Task.WaitAsync(TimeSpan.FromSeconds(6));
            if (Occupied(drive.Letter)) throw new UserError("Occupied");
            string volume = displayName ?? drive.Name;
            if (drive.Label.Length == 0)
            {
                volume = string.Concat(volume.Select(c => "\\/:*?\"<>|".Contains(c) || char.IsControl(c) ? ' ' : c)).Trim();
                if (volume.Length > 32) volume = volume[..(char.IsHighSurrogate(volume[31]) ? 31 : 32)].TrimEnd();
            }
            var parameters = new Dictionary<string, object>
            {
                ["fs"] = mountRemote, ["mountPoint"] = drive.MountPoint,
                ["mountType"] = "cmount",
                ["volname"] = drive.Network ? $@"\\monja-{drive.Id:N}"[..16] + @"\" + volume : volume,
                ["network_mode"] = drive.Network, ["read_only"] = drive.ReadOnly,
                ["vfs_cache_mode"] = drive.Mode, ["vfs_cache_max_size"] = drive.Max,
                ["vfs_cache_max_age"] = drive.Age, ["vfs_cache_min_free_space"] = drive.Free,
                ["dir_cache_time"] = drive.DirectoryAge, ["vfs_write_back"] = drive.Delay,
                ["vfs_read_chunk_streams"] = drive.Streams,
                ["_async"] = true
            };
            if (drive.Ahead.Length > 0) parameters["vfs_read_ahead"] = drive.Ahead;
            if (drive.Poll.Length > 0) parameters["poll_interval"] = drive.Poll;
            Data.Write(CacheBinding(drive), []);
            var job = await Call("mount/mount", parameters);
            var jobId = job.GetProperty("jobid").GetInt64();
            for (int i = 0; i < 60; i++)
            {
                var state = await Call("job/status", new { jobid = jobId });
                if (state.GetProperty("finished").GetBoolean())
                {
                    if (!state.GetProperty("success").GetBoolean())
                    {
                        string? error = state.GetProperty("error").GetString();
                        throw new UserError(AuthError(error) ? "Authentication" : "MountError");
                    }
                    mounted = true;
                    log.Write("INFO", drive.Id.ToString(), "Drive connected.");
                    return;
                }
                await Task.Delay(500);
            }
            throw new UserError("MountError");
        }
        catch
        {
            // A timed-out mount may have completed in the background. Preserve its cache and stop the child.
            if (Alive) child.Kill();
            await child.WaitForExitAsync();
            child.Dispose();
            process = null;
            throw;
        }
    }

    internal static string CacheBinding(Drive drive) => Path.Combine(Data.Root, drive.Id.ToString("N") + ".cache-bound");

    internal void VerifyCacheIdle()
    {
        CheckCacheOwner();
        string metadata = Path.Combine(drive.CacheForEncoding, "vfsMeta");
        if (!Directory.Exists(metadata)) return;
        foreach (string file in Directory.EnumerateFiles(metadata, "*", SearchOption.AllDirectories))
        {
            using var entry = JsonDocument.Parse(File.ReadAllText(file));
            if (!entry.RootElement.TryGetProperty("Dirty", out var dirty) || dirty.ValueKind != JsonValueKind.False)
                throw new UserError("Pending");
        }
    }

    internal async Task<string> VerifyEnhancedTarget(bool bind = false)
    {
        if (drive.Local || !Rclone.ValidName(drive.Account)) throw new UserError("EncodingBackend");
        using var config = await Rclone.ReadRemoteConfig();
        if (!config.RootElement.TryGetProperty(drive.Account, out var remote) ||
            !remote.TryGetProperty("type", out var type) || type.GetString() != "onedrive" ||
            !remote.TryGetProperty("drive_id", out var library) || string.IsNullOrEmpty(library.GetString()))
            throw new UserError("EncodingBackend");
        if (remote.TryGetProperty("encoding", out var encoding) &&
            (encoding.ValueKind != JsonValueKind.String || !string.IsNullOrEmpty(encoding.GetString())))
            throw new UserError("EncodingCustom");

        async Task<EncodingEntry[]> List(string path, bool enhanced)
        {
            string[] flags = enhanced ? ["--onedrive-encoding", OneDriveEncoding.EnhancedOptions] : [];
            try
            {
                string json = await Rclone.Capture(await Rclone.Configured(false,
                    ["lsjson", "--onedrive-expose-onenote-files", ..flags, "--", path]));
                return JsonSerializer.Deserialize<EncodingEntry[]>(json) ?? throw new JsonException();
            }
            catch (Exception error) when (error is UserError or JsonException)
            {
                throw new UserError(enhanced ? "EncodingEnhancedList" : "EncodingLegacyList");
            }
        }

        string legacyPath = drive.Account + ":";
        string enhancedPath = legacyPath;
        string target = remote.TryGetProperty("root_folder_id", out var root) ? root.GetString() ?? "" : "";
        foreach (string part in drive.Folder.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..") throw new UserError("EncodingPath");
            var legacy = await List(legacyPath, false);
            var siblings = await List(enhancedPath, true);
            var named = legacy.Concat(siblings).Where(item => item.IsDir &&
                string.Equals(item.Name, part, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.ID).Distinct(StringComparer.Ordinal).ToArray();
            if (named.Length != 1 || string.IsNullOrEmpty(named[0])) throw new UserError("EncodingPath");
            target = named[0]!;
            var oldMatches = legacy.Where(item => item.IsDir && item.ID == target).ToArray();
            var matches = siblings.Where(item => item.IsDir && item.ID == target).ToArray();
            if (oldMatches.Length != 1 || matches.Length != 1 || !SafeName(matches[0].Name) ||
                legacy.Count(item => SameName(item.Name, oldMatches[0].Name)) != 1 ||
                siblings.Count(item => SameName(item.Name, matches[0].Name)) != 1)
                throw new UserError("EncodingPath");
            legacyPath += (legacyPath.EndsWith(':') ? "" : "/") + oldMatches[0].Name;
            enhancedPath += (enhancedPath.EndsWith(':') ? "" : "/") + matches[0].Name;
        }

        var before = await List(legacyPath, false);
        var after = await List(enhancedPath, true);
        if (!EncodingListingsMatch(before, after))
            throw new UserError(after.Any(item => !SafeName(item.Name)) ||
                after.Select(item => item.Name.Normalize()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != after.Length
                ? "EncodingCollision" : "EncodingIdentity");

        string binding = Path.Combine(drive.CacheForEncoding, "enhanced-target.json");
        string identity = JsonSerializer.Serialize(new[] { library.GetString(), target });
        if (File.Exists(binding))
        {
            if (File.ReadAllText(binding) != identity) throw new UserError("EncodingCacheTarget");
        }
        else if (Directory.Exists(drive.CacheForEncoding)) throw new UserError("EncodingCacheTarget");
        else if (bind)
        {
            Directory.CreateDirectory(drive.CacheForEncoding);
            Data.Write(binding, Encoding.UTF8.GetBytes(identity));
        }
        return enhancedPath;
    }

    internal sealed record EncodingEntry(string Name, string? ID, bool IsDir);

    private static bool SameName(string a, string b) =>
        string.Equals(a.Normalize(), b.Normalize(), StringComparison.OrdinalIgnoreCase);

    private static bool SafeName(string name) =>
        !string.IsNullOrEmpty(name) && !name.EndsWith('.') && !name.EndsWith(' ') &&
        !name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c) || c is >= '\uF000' and <= '\uF0FF');

    internal static bool EncodingListingsMatch(EncodingEntry[] before, EncodingEntry[] after) =>
        before.Length == after.Length &&
        before.All(item => !string.IsNullOrEmpty(item.ID)) &&
        before.Select(item => (item.ID, item.IsDir)).Distinct().Count() == before.Length &&
        before.Select(item => (item.ID, item.IsDir)).ToHashSet().SetEquals(after.Select(item => (item.ID, item.IsDir))) &&
        after.All(item => SafeName(item.Name)) &&
        after.Select(item => item.Name.Normalize()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == after.Length;

    private void OnLog(string? line)
    {
        if (line is null) return;
        var match = Regex.Match(line, @"Serving remote control on http://127\.0\.0\.1:(\d+)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out int number))
            listening.TrySetResult(number);
        // Backend output can contain signed URLs or tokens. Classify events without saving raw output.
        if (line.Contains("ERROR :", StringComparison.Ordinal))
            log.Write("ERROR", drive.Id.ToString(), AuthError(line) ? "Authentication failed."
                : line.Contains("no space", StringComparison.OrdinalIgnoreCase) ? "Insufficient disk space."
                : "rclone reported an operation error.");
        else if (line.Contains("Copied", StringComparison.Ordinal) || line.Contains("upload succeeded", StringComparison.OrdinalIgnoreCase))
            log.Write("INFO", drive.Id.ToString(), "rclone reported a successful transfer.");
        else if (line.Contains("NOTICE:", StringComparison.Ordinal) || line.Contains("WARN", StringComparison.Ordinal))
            log.Write("WARN", drive.Id.ToString(), "rclone reported a warning.");
    }

    private static bool AuthError(string? text) => text is not null &&
        (text.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("reconnect", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("401", StringComparison.Ordinal));

    internal async Task<JsonElement> Call(string command, object? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/{command}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes("monja:" + secret)));
        request.Content = JsonContent.Create(body ?? new { });
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        return document.RootElement.Clone();
    }

    internal async Task<CacheState?> ReadCache()
    {
        try
        {
            var state = await Call("vfs/stats");
            var disk = state.GetProperty("diskCache");
            Cache = new CacheState(disk.GetProperty("uploadsQueued").GetInt64(),
                disk.GetProperty("uploadsInProgress").GetInt64(), disk.GetProperty("erroredFiles").GetInt64(),
                disk.GetProperty("bytesUsed").GetInt64(), disk.GetProperty("outOfSpace").GetBoolean());
        }
        catch { Cache = null; }
        return Cache;
    }

    internal async Task Poll()
    {
        if (!Mounted) return;
        var cache = ReadCache();
        var transfers = Read("core/stats");
        var queue = Read("vfs/queue");
        await Task.WhenAll(cache, transfers, queue);
        Transfers = await transfers;
        Queue = await queue;
        if (polls++ % 12 == 0)
            Capacity = await Read("operations/about", new { fs = drive.Remote });
    }

    private async Task<JsonElement> Read(string command, object? body = null)
    {
        try { return await Call(command, body); }
        catch { return default; }
    }

    internal async Task Disconnect(bool force)
    {
        if (Mounted)
        {
            if (!force && (await ReadCache()) is not { Idle: true } &&
                !(drive.ReadOnly && drive.Mode == "off"))
                throw new UserError("Pending");
            await Call("mount/unmount", new { mountPoint = drive.MountPoint });
            mounted = false;
        }
        if (Alive)
        {
            try { await Call("core/quit"); }
            catch (HttpRequestException) { /* The reply can be interrupted by process shutdown. */ }
            await process!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        process?.Dispose();
        process = null;
        log.Write("INFO", drive.Id.ToString(), "Drive disconnected.");
    }

    internal void DisposeExited()
    {
        if (Alive) return;
        process?.Dispose();
        process = null;
    }

    private sealed record Owner(int Pid, long Started);
}
