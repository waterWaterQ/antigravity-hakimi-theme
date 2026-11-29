using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntigravityEnergy;

[JsonConverter(typeof(JsonStringEnumConverter<WidgetDisplayMode>))]
public enum WidgetDisplayMode { Expanded, Collapsed, Hidden }

public sealed class AppSettings
{
    public static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    public static string SettingsPath => Path.Combine(Root, "settings.json");

    public const string DefaultAnchor = "sidebar-bottom";
    public string Anchor { get; set; } = DefaultAnchor;
    public string ActiveGroupId { get; set; } = "gemini-models";
    public int PollIntervalSeconds { get; set; } = 20;
    public int ContextLimitTokens { get; set; } = 300_000;
    public double SidebarEstimate { get; set; } = 248;
    public double? OffsetX { get; set; }
    public double? OffsetY { get; set; }
    public WidgetDisplayMode DisplayMode { get; set; } = WidgetDisplayMode.Expanded;
    public WidgetDisplayMode ResumeMode { get; set; } = WidgetDisplayMode.Expanded;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CustomOffsetX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CustomOffsetY { get; set; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath, Encoding.UTF8), JsonOpts);
                if (loaded is not null)
                {
                    if (loaded.ContextLimitTokens < 32_000) loaded.ContextLimitTokens = 300_000;
                    if (string.IsNullOrEmpty(loaded.Anchor) || loaded.Anchor is "composer-top" or "top-center")
                        loaded.Anchor = DefaultAnchor;
                    if (!Enum.IsDefined(loaded.DisplayMode)) loaded.DisplayMode = WidgetDisplayMode.Expanded;
                    loaded.ResumeMode = loaded.DisplayMode switch
                    {
                        WidgetDisplayMode.Hidden when loaded.ResumeMode == WidgetDisplayMode.Collapsed => WidgetDisplayMode.Collapsed,
                        WidgetDisplayMode.Collapsed => WidgetDisplayMode.Collapsed,
                        _ => WidgetDisplayMode.Expanded
                    };
                    return loaded;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Root);
            string tempPath = SettingsPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(this, JsonOpts), Encoding.UTF8);
            File.Move(tempPath, SettingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.LogError(ex);
        }
    }
}

public sealed class ContextSnapshot
{
    public string ConversationId { get; set; } = "";
    public string Title { get; set; } = "";
    public long ContextTokens { get; set; }
    public long LastInputTokens { get; set; }
    public long LastCacheReadTokens { get; set; }
    public long LastOutputTokens { get; set; }
    public long TotalTokens { get; set; }
    public int ModelTurns { get; set; }
    public string ModelName { get; set; } = "";
    public DateTimeOffset? UpdatedAt { get; set; }
    public bool HasData { get; set; }

    public double CacheHitRatio => ContextTokens > 0 ? Math.Clamp((double)LastCacheReadTokens / ContextTokens * 100.0, 0, 100) : 0;

    public static string FormatCompact(long n)
    {
        if (n >= 1_000_000) return $"{n / 1_000_000.0:0.0}M";
        if (n >= 1_000) return n % 1_000 == 0 ? $"{n / 1_000}k" : $"{n / 1_000.0:0.0}k";
        return n.ToString();
    }

    public static ContextSnapshot Sample() => new()
    {
        ConversationId = "demo-session",
        Title = "能量条与上下文优化",
        HasData = true,
        ContextTokens = 148_400,
        LastInputTokens = 2_320,
        LastCacheReadTokens = 146_080,
        LastOutputTokens = 990,
        TotalTokens = 1_260_000,
        ModelTurns = 18,
        ModelName = "gemini-4-neon",
        UpdatedAt = DateTimeOffset.Now
    };
}

public sealed record ConversationSummary(string ConversationId, string Title, long ContextTokens, DateTime ActivityUtc);

public sealed record ContextScanResult(
    ContextSnapshot Active,
    string AutoLatestConversationId,
    DateTime AutoLatestActivityUtc,
    string Fingerprint,
    List<ConversationSummary> Recent);

public static class TranscriptContextReader
{
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, (DateTime WriteUtc, long Length, ContextSnapshot Snap)> ParseCache = new(StringComparer.OrdinalIgnoreCase);

    public static ContextSnapshot ReadLatest() => Scan(null).Active;

    public static ContextScanResult Scan(string? pinnedConversationId, int maxRecent = 6)
    {
        try
        {
            string agyRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity");
            string brainDir = Path.Combine(agyRoot, "brain");
            if (!Directory.Exists(brainDir))
                return new ContextScanResult(new ContextSnapshot(), "", DateTime.MinValue, "empty", []);

            string convDir = Path.Combine(agyRoot, "conversations");
            string annDir = Path.Combine(agyRoot, "annotations");

            var candidates = new List<(string Id, FileInfo Transcript, DateTime ActivityUtc)>();
            foreach (var dir in Directory.EnumerateDirectories(brainDir))
            {
                string convId = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(convId) || convId.Equals("tempmediaStorage", StringComparison.OrdinalIgnoreCase))
                    continue;
                string candidate = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                try
                {
                    if (!File.Exists(candidate)) continue;
                    var fi = new FileInfo(candidate);
                    DateTime activity = fi.LastWriteTimeUtc;

                    // Also check Antigravity's per-conversation state/annotation timestamps for switch signals
                    string convPb = Path.Combine(convDir, convId + ".pb");
                    if (File.Exists(convPb))
                    {
                        var t = File.GetLastWriteTimeUtc(convPb);
                        if (t > activity) activity = t;
                    }
                    string annPb = Path.Combine(annDir, convId + ".pbtxt");
                    if (File.Exists(annPb))
                    {
                        var t = File.GetLastWriteTimeUtc(annPb);
                        if (t > activity) activity = t;
                    }

                    candidates.Add((convId, fi, activity));
                }
                catch { }
            }

            if (candidates.Count == 0)
                return new ContextScanResult(new ContextSnapshot(), "", DateTime.MinValue, "none", []);

            candidates.Sort((a, b) => b.ActivityUtc.CompareTo(a.ActivityUtc));
            var top = candidates.Take(maxRecent).ToList();

            var recent = new List<ConversationSummary>();
            var parsedMap = new Dictionary<string, ContextSnapshot>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in top)
            {
                var snap = ParseWithCache(item.Id, item.Transcript);
                if (!snap.HasData) continue;
                parsedMap[item.Id] = snap;
                recent.Add(new ConversationSummary(item.Id, snap.Title, snap.ContextTokens, item.ActivityUtc));
            }

            if (recent.Count == 0)
                return new ContextScanResult(new ContextSnapshot(), "", DateTime.MinValue, "nodata", []);

            string autoLatestId = recent[0].ConversationId;
            DateTime autoLatestUtc = recent[0].ActivityUtc;

            string activeId = !string.IsNullOrEmpty(pinnedConversationId) && parsedMap.ContainsKey(pinnedConversationId)
                ? pinnedConversationId
                : autoLatestId;

            var activeSnap = parsedMap[activeId];
            var activeEntry = top.First(x => x.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase));
            string fingerprint = $"{activeId}|{activeEntry.Transcript.LastWriteTimeUtc.Ticks}|{activeEntry.Transcript.Length}|{autoLatestId}|{autoLatestUtc.Ticks}|{recent.Count}";

            return new ContextScanResult(activeSnap, autoLatestId, autoLatestUtc, fingerprint, recent);
        }
        catch
        {
            return new ContextScanResult(new ContextSnapshot(), "", DateTime.MinValue, "err", []);
        }
    }

    private static ContextSnapshot ParseWithCache(string convId, FileInfo fi)
    {
        DateTime writeUtc = fi.LastWriteTimeUtc;
        long length = fi.Length;

        lock (CacheLock)
        {
            if (ParseCache.TryGetValue(fi.FullName, out var cached)
                && cached.WriteUtc == writeUtc
                && cached.Length == length)
            {
                return cached.Snap;
            }
        }

        var parsed = ParseTranscriptFile(convId, fi);
        lock (CacheLock)
        {
            ParseCache[fi.FullName] = (writeUtc, length, parsed);
        }
        return parsed;
    }

    private static ContextSnapshot ParseTranscriptFile(string convId, FileInfo fi)
    {
        long total = 0;
        int turns = 0;
        long lastIn = 0, lastCache = 0, lastOut = 0;
        string lastModel = "";
        string firstTitle = "";
        string latestTitle = "";
        DateTimeOffset? lastAt = null;
        bool foundAny = false;

        try
        {
            using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                bool hasTokens = line.Contains("\"input_tokens\"", StringComparison.Ordinal);
                bool isUserInput = line.Contains("\"USER_INPUT\"", StringComparison.Ordinal);
                if (!hasTokens && !isUserInput) continue;

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;

                    if (isUserInput && root.TryGetProperty("content", out var pContent) && pContent.ValueKind == JsonValueKind.String)
                    {
                        string extracted = ExtractUserSnippet(pContent.GetString() ?? "");
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            if (string.IsNullOrEmpty(firstTitle)) firstTitle = extracted;
                            latestTitle = extracted;
                        }
                    }

                    if (!hasTokens) continue;
                    long inp = root.TryGetProperty("input_tokens", out var pIn) && pIn.TryGetInt64(out var vIn) ? vIn : 0;
                    long cache = root.TryGetProperty("cache_read_tokens", out var pCache) && pCache.TryGetInt64(out var vCache) ? vCache : 0;
                    long outp = root.TryGetProperty("output_tokens", out var pOut) && pOut.TryGetInt64(out var vOut) ? vOut : 0;
                    if (inp + cache + outp <= 0) continue;

                    foundAny = true;
                    turns++;
                    total += inp + cache + outp;
                    lastIn = inp;
                    lastCache = cache;
                    lastOut = outp;
                    if (root.TryGetProperty("model", out var pModel) && pModel.ValueKind == JsonValueKind.String)
                        lastModel = pModel.GetString() ?? lastModel;
                    if (root.TryGetProperty("created_at", out var pAt) && pAt.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(pAt.GetString(), out var dt))
                        lastAt = dt;
                }
                catch { }
            }
        }
        catch { }

        if (!foundAny) return new ContextSnapshot { ConversationId = convId };

        string shortId = convId.Length > 6 ? convId[..6] : convId;
        string title = !string.IsNullOrEmpty(latestTitle) ? latestTitle
            : !string.IsNullOrEmpty(firstTitle) ? firstTitle
            : $"对话 #{shortId}";

        return new ContextSnapshot
        {
            ConversationId = convId,
            Title = title,
            HasData = true,
            ContextTokens = lastIn + lastCache,
            LastInputTokens = lastIn,
            LastCacheReadTokens = lastCache,
            LastOutputTokens = lastOut,
            TotalTokens = total,
            ModelTurns = turns,
            ModelName = lastModel,
            UpdatedAt = lastAt ?? new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero)
        };
    }

    private static string ExtractUserSnippet(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string text = raw;
        int start = text.IndexOf("<USER_REQUEST>", StringComparison.Ordinal);
        if (start >= 0)
        {
            start += "<USER_REQUEST>".Length;
            int end = text.IndexOf("</USER_REQUEST>", start, StringComparison.Ordinal);
            text = end > start ? text[start..end] : text[start..];
        }
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        while (text.Contains("  ", StringComparison.Ordinal))
            text = text.Replace("  ", " ", StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(text) || text.StartsWith("/compact", StringComparison.OrdinalIgnoreCase))
            return "";

        return text.Length > 13 ? text[..13] + "…" : text;
    }
}

public sealed class QuotaSnapshot
{
    [JsonPropertyName("fetched_at")] public DateTimeOffset? FetchedAt { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("account_email")] public string AccountEmail { get; set; } = "";
    [JsonPropertyName("account_plan")] public string AccountPlan { get; set; } = "";
    [JsonPropertyName("ai_credits")] public double? AiCredits { get; set; }
    [JsonPropertyName("groups")] public List<QuotaGroup> Groups { get; set; } = [];
    [JsonPropertyName("summary_note")] public string SummaryNote { get; set; } = "";
    [JsonIgnore] public string? Error { get; set; }

    public QuotaGroup? FindGroup(string id)
        => Groups.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Groups.FirstOrDefault();

    public static QuotaSnapshot Sample()
    {
        var now = DateTimeOffset.Now;
        return new QuotaSnapshot
        {
            FetchedAt = now,
            Source = "app_local",
            AccountPlan = "Google AI Pro",
            AiCredits = 500,
            Groups =
            [
                new QuotaGroup
                {
                    Id = "gemini-models",
                    DisplayName = "Gemini Models",
                    ShortLabel = "Gemini",
                    AccentKey = "gemini",
                    Buckets =
                    [
                        new QuotaBucket
                        {
                            BucketId = "gemini-5h",
                            DisplayName = "Five Hour Limit Remaining",
                            Cadence = new BucketCadence { Kind = "five_hour" },
                            WindowMinutes = 300,
                            RemainingFraction = 0.72,
                            ResetTime = now.AddHours(3).AddMinutes(18)
                        },
                        new QuotaBucket
                        {
                            BucketId = "gemini-weekly",
                            DisplayName = "Weekly Limit Remaining",
                            Cadence = new BucketCadence { Kind = "weekly" },
                            WindowMinutes = 10080,
                            RemainingFraction = 0.94,
                            ResetTime = now.AddDays(6).AddHours(21)
                        }
                    ]
                },
                new QuotaGroup
                {
                    Id = "claude-and-gpt-models",
                    DisplayName = "Claude and GPT models",
                    ShortLabel = "Claude/GPT",
                    AccentKey = "claude",
                    Buckets =
                    [
                        new QuotaBucket
                        {
                            BucketId = "3p-5h",
                            DisplayName = "Five Hour Limit Remaining",
                            Cadence = new BucketCadence { Kind = "five_hour" },
                            WindowMinutes = 300,
                            RemainingFraction = 1.0,
                            ResetTime = null
                        },
                        new QuotaBucket
                        {
                            BucketId = "3p-weekly",
                            DisplayName = "Weekly Limit Remaining",
                            Cadence = new BucketCadence { Kind = "weekly" },
                            WindowMinutes = 10080,
                            RemainingFraction = 1.0,
                            ResetTime = null
                        }
                    ]
                }
            ]
        };
    }
}

public sealed class QuotaGroup
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("short_label")] public string ShortLabel { get; set; } = "";
    [JsonPropertyName("accent_key")] public string AccentKey { get; set; } = "";
    [JsonPropertyName("buckets")] public List<QuotaBucket> Buckets { get; set; } = [];

    public QuotaBucket? FiveHour => Buckets.FirstOrDefault(b => b.Cadence?.Kind == "five_hour");
    public QuotaBucket? Weekly => Buckets.FirstOrDefault(b => b.Cadence?.Kind == "weekly");
}

public sealed class QuotaBucket
{
    [JsonPropertyName("bucket_id")] public string BucketId { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("cadence")] public BucketCadence? Cadence { get; set; }
    [JsonPropertyName("window_minutes")] public int WindowMinutes { get; set; }
    [JsonPropertyName("remaining_fraction")] public double RemainingFraction { get; set; }
    [JsonPropertyName("reset_time")] public DateTimeOffset? ResetTime { get; set; }
    [JsonPropertyName("reset_description")] public string? ResetDescription { get; set; }
    [JsonPropertyName("disabled")] public bool Disabled { get; set; }

    public double RemainingPercent => Math.Clamp(RemainingFraction * 100.0, 0.0, 100.0);

    // Local clock time format matching Claude energy-bar: "01:52" for 5h, "12/03 20:27" for weekly, "已重置" when full/expired
    public string FormatResetClock(bool isWeekly)
    {
        if (ResetTime is null) return "已重置";
        var local = ResetTime.Value.ToLocalTime();
        if (local <= DateTimeOffset.Now) return "已重置";
        // Round up to the next minute cleanly
        if (local.Second > 0 || local.Millisecond > 0)
            local = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, local.Offset).AddMinutes(1);
        return isWeekly ? local.ToString("M/d HH:mm") : local.ToString("HH:mm");
    }
}

public sealed class BucketCadence
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
}

public static class QuotaProbe
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public static string FindProbeExecutable()
    {
        string[] candidates =
        [
            Path.Combine(AppSettings.Root, "tools", "antigravity-island.exe"),
            Path.Combine(AppContext.BaseDirectory, "antigravity-island.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "scratch", "antigravity-island", "app", "antigravity-island.exe")
        ];
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    public static async Task<QuotaSnapshot> FetchAsync(CancellationToken ct = default)
    {
        string legacyExe = FindProbeExecutable();
        QuotaSnapshot? legacyResult = null;
        if (File.Exists(legacyExe))
        {
            legacyResult = await RunProbeAsync(legacyExe, officialCli: false, ct);
            if (legacyResult.Error is null || ct.IsCancellationRequested) return legacyResult;
        }

        string? cli = FindOfficialCli();
        return cli is null
            ? legacyResult ?? new QuotaSnapshot { Error = "未找到 Antigravity CLI（agy）或旧版额度探测组件" }
            : await RunProbeAsync(cli, officialCli: true, ct);
    }

    private static string? FindOfficialCli()
    {
        string[] locations =
        [
            Path.Combine(AppSettings.Root, "tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin")
        ];
        var pathEntries = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return locations.Concat(pathEntries)
            .Select(directory => directory.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(directory => Path.Combine(directory, "agy.exe"))
            .FirstOrDefault(File.Exists);
    }

    private static async Task<QuotaSnapshot> RunProbeAsync(string exe, bool officialCli, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = officialCli,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (officialCli)
            {
                psi.WorkingDirectory = Path.GetDirectoryName(exe)!;
                foreach (string arg in new[] { "--print", "/usage", "--output-format", "json", "--print-timeout", "10s" })
                    psi.ArgumentList.Add(arg);
            }
            else
            {
                psi.ArgumentList.Add("--probe");
                psi.ArgumentList.Add("--json");
            }

            using var proc = Process.Start(psi);
            if (proc is null) return new QuotaSnapshot { Error = "无法启动探测进程" };
            using var job = Native.TryAttachProbeJob(proc);
            if (officialCli) proc.StandardInput.Close();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(officialCli ? 15 : 10));
            var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var exitTask = proc.WaitForExitAsync(timeoutCts.Token);
            // Cancel the child before the I/O continuations can dispose this registration.
            using var stopProbe = timeoutCts.Token.Register(() =>
            {
                if (job is not null)
                {
                    job.Dispose();
                    return;
                }
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });

            await Task.WhenAll(exitTask, outTask, errTask);

            string stdout = (await outTask).Trim();
            string stderr = (await errTask).Trim();
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
                return new QuotaSnapshot { Error = ProbeFailure(officialCli, stderr + "\n" + stdout) };

            int jsonStart = stdout.IndexOf('{');
            if (jsonStart > 0) stdout = stdout[jsonStart..];
            var snap = officialCli ? ParseOfficialUsage(stdout) : JsonSerializer.Deserialize<QuotaSnapshot>(stdout, JsonOpts);
            if (snap?.Groups is not { Count: > 0 })
                return new QuotaSnapshot { Error = ProbeFailure(officialCli, stdout + "\n" + stderr) };
            snap.FetchedAt ??= DateTimeOffset.Now;
            return snap;
        }
        catch (OperationCanceledException)
        {
            return new QuotaSnapshot { Error = "读取超时" };
        }
        catch (JsonException)
        {
            return new QuotaSnapshot { Error = "额度来源返回了无法识别的数据" };
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return new QuotaSnapshot { Error = "无法运行额度探测组件" };
        }
    }

    private static string ProbeFailure(bool officialCli, string output)
    {
        if (!officialCli) return "旧版探测组件没有返回额度数据";
        if (output.Contains("sign in", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("log in", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("not logged in", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("not authenticated", StringComparison.OrdinalIgnoreCase))
            return "请先在 Antigravity CLI 登录，再刷新额度";
        return "Antigravity CLI 没有返回额度数据";
    }

    private static QuotaSnapshot? ParseOfficialUsage(string json)
    {
        var command = JsonSerializer.Deserialize<CliResult>(json, JsonOpts)?.Command;
        if (command?.Name != "usage" || command.Data?.Groups is not { } groups) return null;

        var snapshot = new QuotaSnapshot { Source = "antigravity_cli" };
        foreach (var item in groups)
        {
            if (item?.Buckets is not { } buckets || string.IsNullOrWhiteSpace(item.Name)) continue;
            var group = new QuotaGroup { DisplayName = item.Name, ShortLabel = item.Name };
            foreach (var bucket in buckets)
            {
                if (bucket?.RemainingFraction is not double fraction || !double.IsFinite(fraction)) continue;
                var kind = bucket.Window switch
                {
                    "5h" => "five_hour",
                    "weekly" => "weekly",
                    _ => null
                };
                if (kind is null) continue;
                group.Buckets.Add(new QuotaBucket
                {
                    BucketId = bucket.Id ?? "",
                    DisplayName = bucket.Name ?? "",
                    Cadence = new BucketCadence { Kind = kind },
                    WindowMinutes = kind == "weekly" ? 10080 : 300,
                    RemainingFraction = fraction,
                    ResetTime = DateTimeOffset.TryParse(bucket.ResetTime, out var reset) ? reset : null
                });
            }
            if (group.Buckets.Count == 0) continue;

            if (group.Buckets.Any(b => b.BucketId.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)))
            {
                group.Id = "gemini-models";
                group.ShortLabel = "Gemini";
                group.AccentKey = "gemini";
            }
            else if (group.Buckets.Any(b => b.BucketId.StartsWith("3p-", StringComparison.OrdinalIgnoreCase)))
            {
                group.Id = "claude-and-gpt-models";
                group.ShortLabel = "Claude/GPT";
                group.AccentKey = "claude";
            }
            else
            {
                group.Id = group.DisplayName;
            }
            snapshot.Groups.Add(group);
        }
        return snapshot;
    }

    private sealed record CliResult(CliCommand? Command);
    private sealed record CliCommand(string? Name, CliQuotaData? Data);
    private sealed record CliQuotaData(List<CliQuotaGroup?>? Groups);
    private sealed record CliQuotaGroup(string? Name, List<CliQuotaBucket?>? Buckets);
    private sealed record CliQuotaBucket(
        string? Id,
        string? Name,
        string? Window,
        [property: JsonPropertyName("remaining_fraction")] double? RemainingFraction,
        [property: JsonPropertyName("reset_time")] string? ResetTime);
}
