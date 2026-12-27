using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RxNeL;

public sealed class RecentGame
{
    public long PlaceId { get; set; }
    public long UniverseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string IconUrl { get; set; } = string.Empty;
    public DateTimeOffset LastPlayed { get; set; }

    /// <summary>没有解析到名字时的兜底显示（UI 用）。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Place {PlaceId}" : Name;

    public string LastPlayedText
    {
        get
        {
            var span = DateTimeOffset.Now - LastPlayed;

            if (span.TotalMinutes < 1) return "刚刚";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} 分钟前";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours} 小时前";
            if (span.TotalDays < 30) return $"{(int)span.TotalDays} 天前";

            return LastPlayed.LocalDateTime.ToString("MM-dd");
        }
    }

    public string GameUrl => $"https://www.roblox.com/games/{PlaceId}";
}

/// <summary>
/// 最近玩过的体验：从 Roblox 本地日志里抽 placeId + 时间，再补名字和图标。
/// 不依赖账号登录，也不需要 cookie —— 只读日志 + 公开接口。
/// </summary>
public static class RecentGames
{
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    private static readonly string CacheFile = Path.Combine(Paths.AppDir, "recent.json");
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object StateLock = new();
    private static readonly Dictionary<long, DateTime> MetadataRetryAfter = new();

    private static List<RecentGame> _latest = new();
    private static string _lastSignature = string.Empty;
    private static DateTime _lastRefreshUtc = DateTime.MinValue;
    private static Timer? _timer;

    /// <summary>刷新完成后触发（可能来自后台线程，订阅方自行切回 UI 线程）。</summary>
    public static event Action<List<RecentGame>>? Updated;

    public static IReadOnlyList<RecentGame> Latest
    {
        get { lock (StateLock) return _latest.ToList(); }
    }

    /// <summary>启动周期自动刷新（幂等）：默认每 45 秒扫一次日志，只对缺失的元数据发请求。</summary>
    public static void StartAutoRefresh(TimeSpan? interval = null)
    {
        lock (StateLock)
        {
            if (_timer is not null) return;

            _timer = new Timer(_ => _ = RefreshSafelyAsync(), null,
                TimeSpan.FromSeconds(2), interval ?? TimeSpan.FromSeconds(45));
        }
    }

    public static async Task RefreshIfStaleAsync(int minSeconds = 8)
    {
        if ((DateTime.UtcNow - _lastRefreshUtc).TotalSeconds < minSeconds) return;

        await RefreshSafelyAsync();
    }

    private static async Task RefreshSafelyAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Logger.Warn($"自动刷新最近游戏失败：{ex.Message}");
        }
    }

    public static List<RecentGame> Load()
    {
        try
        {
            if (!File.Exists(CacheFile)) return new();

            var list = JsonSerializer.Deserialize<List<RecentGame>>(File.ReadAllText(CacheFile)) ?? new();

            // 旧版本会把「Place 123」这种兜底名写进缓存，读出来时视为未解析，等自动刷新去补
            foreach (var game in list)
            {
                if (string.Equals(game.Name, $"Place {game.PlaceId}", StringComparison.OrdinalIgnoreCase))
                    game.Name = string.Empty;

                if (!string.IsNullOrEmpty(game.IconUrl) && !File.Exists(game.IconUrl))
                    game.IconUrl = string.Empty;
            }

            // 同一 universe 的多个 placeId 只保留最近一次，缺失的名称/图标用同组补齐
            return list
                .GroupBy(g => g.UniverseId > 0 ? $"u{g.UniverseId}" : $"#{g.PlaceId}")
                .Select(group =>
                {
                    var items = group.ToList();
                    var best = items.OrderByDescending(x => x.LastPlayed).First();

                    if (string.IsNullOrEmpty(best.Name))
                        best.Name = items.FirstOrDefault(x => !string.IsNullOrEmpty(x.Name))?.Name ?? string.Empty;

                    if (string.IsNullOrEmpty(best.IconUrl))
                        best.IconUrl = items.FirstOrDefault(x => !string.IsNullOrEmpty(x.IconUrl))?.IconUrl ?? string.Empty;

                    return best;
                })
                .OrderByDescending(g => g.LastPlayed)
                .ToList();
        }
        catch
        {
            return new();
        }
    }

    public static void Save(List<RecentGame> games)
    {
        try
        {
            Directory.CreateDirectory(Paths.AppDir);
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(games));
        }
        catch (Exception ex)
        {
            Logger.Warn($"保存最近游戏失败：{ex.Message}");
        }
    }

    /// <summary>扫描日志，补全名字和图标，返回最新的若干条。</summary>
    public static async Task<List<RecentGame>> RefreshAsync(int take = 14)
    {
        await Gate.WaitAsync();

        try
        {
            var found = ScanLogs();
            var cachedList = Load();
            var cached = cachedList
                .GroupBy(g => g.PlaceId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastPlayed).First());

            var result = new List<RecentGame>();

            // 日志会轮转删除，缓存里保留的历史也并进列表，避免“最近玩过”莫名少几条
            var times = new Dictionary<long, DateTimeOffset>();

            foreach (var item in cachedList)
            {
                // 旧缓存里解析失败的废条目（没有 universe 也没有名字）不参与展示
                if (item.UniverseId == 0 && string.IsNullOrWhiteSpace(item.Name)) continue;
                times[item.PlaceId] = item.LastPlayed;
            }

            foreach (var (placeId, time) in found)
            {
                if (!times.TryGetValue(placeId, out var existing) || time > existing)
                    times[placeId] = time;
            }

            // 多取一些，去重（同一 universe 多个 placeId）后仍能凑够 take 条
            foreach (var (placeId, time) in times.OrderByDescending(f => f.Value).Take(take * 3))
            {
                cached.TryGetValue(placeId, out var known);

                result.Add(new RecentGame
                {
                    PlaceId = placeId,
                    UniverseId = known?.UniverseId ?? 0,
                    Name = known?.Name ?? string.Empty,
                    IconUrl = known?.IconUrl ?? string.Empty,
                    LastPlayed = time
                });
            }

            // 同一 universe 已经有解析结果（名字/图标）时直接复用
            var byUniverse = cachedList
                .Where(g => g.UniverseId > 0)
                .GroupBy(g => g.UniverseId)
                .ToDictionary(g => g.Key, g => g
                    .OrderByDescending(x => !string.IsNullOrEmpty(x.Name))
                    .ThenByDescending(x => !string.IsNullOrEmpty(x.IconUrl))
                    .First());

            foreach (var game in result)
            {
                if (game.UniverseId > 0 && byUniverse.TryGetValue(game.UniverseId, out var meta))
                {
                    if (string.IsNullOrEmpty(game.Name)) game.Name = meta.Name;
                    if (string.IsNullOrEmpty(game.IconUrl)) game.IconUrl = meta.IconUrl;
                }
            }

            var needMeta = result.Where(r => string.IsNullOrEmpty(r.Name) || string.IsNullOrEmpty(r.IconUrl)).ToList();

            if (needMeta.Count > 0)
                await FillMetaAsync(needMeta);

            // 同一个体验可能有多个 placeId（BloxStrike / Rivals 就是），按 universe 去重保留最近一次
            static string Key(RecentGame g)
            {
                if (g.UniverseId > 0) return $"u{g.UniverseId}";
                if (string.IsNullOrWhiteSpace(g.Name)) return $"#{g.PlaceId}";

                var core = Regex.Replace(g.Name, @"^\s*(\[[^\]]*\]\s*)+", "").Trim().ToLowerInvariant();
                return core.Length == 0 ? $"#{g.PlaceId}" : core;
            }

            var deduped = new List<RecentGame>();

            foreach (var group in result.GroupBy(Key))
            {
                var items = group.ToList();
                var best = items.OrderByDescending(x => x.LastPlayed).First();

                if (string.IsNullOrEmpty(best.Name))
                    best.Name = items.FirstOrDefault(x => !string.IsNullOrEmpty(x.Name))?.Name ?? string.Empty;

                if (string.IsNullOrEmpty(best.IconUrl))
                    best.IconUrl = items.FirstOrDefault(x => !string.IsNullOrEmpty(x.IconUrl))?.IconUrl ?? string.Empty;

                deduped.Add(best);
            }

            deduped = deduped.OrderByDescending(g => g.LastPlayed).Take(take).ToList();

            // 合并回缓存：保留去重后的条目与更早的历史，但用解析后的元数据覆盖旧占位
            var merged = deduped
                .Concat(cachedList.Where(g => deduped.All(d => d.PlaceId != g.PlaceId)))
                .GroupBy(g => g.PlaceId)
                .Select(g => g.First())
                .ToList();

            Save(merged);

            var signature = string.Join("|", deduped.Select(g =>
                $"{g.PlaceId}:{g.UniverseId}:{g.Name}:{g.IconUrl}:{g.LastPlayed:o}"));

            List<RecentGame>? notify = null;

            lock (StateLock)
            {
                _lastRefreshUtc = DateTime.UtcNow;

                if (signature != _lastSignature)
                {
                    _lastSignature = signature;
                    _latest = deduped;
                    notify = deduped.ToList();
                }
                else if (_latest.Count == 0 && deduped.Count > 0)
                {
                    _latest = deduped;
                    notify = deduped.ToList();
                }
            }

            if (notify is not null)
                Updated?.Invoke(notify);

            return deduped;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>日志里形如 placeId: 920587237 / placeId=920587237 / placeId:920587237</summary>
    private static List<(long PlaceId, DateTimeOffset Time)> ScanLogs()
    {
        var seen = new Dictionary<long, DateTimeOffset>();

        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

            if (!Directory.Exists(dir)) return new();

            foreach (var file in Directory.GetFiles(dir, "*.log"))
            {
                var name = Path.GetFileName(file);

                // 只看玩家会话日志，安装器 / 崩溃报告里的 placeId 不算“玩过”
                if (name.Contains("Installer", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Crash", StringComparison.OrdinalIgnoreCase) ||
                    !name.Contains("Player", StringComparison.OrdinalIgnoreCase))
                    continue;

                var stamp = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);

                string text;

                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream);
                    text = reader.ReadToEnd();
                }
                catch
                {
                    continue;
                }

                foreach (Match match in Regex.Matches(text, @"placeId["":=\s]+(\d{3,})", RegexOptions.IgnoreCase))
                {
                    if (!long.TryParse(match.Groups[1].Value, out var placeId)) continue;
                    if (placeId < 1000) continue;

                    var line = LineOf(text, match.Index);
                    var time = ParseTimestamp(line) ?? stamp;

                    if (!seen.TryGetValue(placeId, out var existing) || time > existing)
                        seen[placeId] = time;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"扫描日志失败：{ex.Message}");
        }

        return seen.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    private static string LineOf(string text, int index)
    {
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1));
        var end = text.IndexOf('\n', index);

        start = start < 0 ? 0 : start + 1;
        end = end < 0 ? text.Length : end;

        return text[start..Math.Min(end, start + 200)];
    }

    private static DateTimeOffset? ParseTimestamp(string line)
    {
        var match = Regex.Match(line, @"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z)");

        return match.Success && DateTimeOffset.TryParse(match.Groups[1].Value, out var parsed)
            ? parsed
            : null;
    }

    private static async Task FillMetaAsync(List<RecentGame> games)
    {
        foreach (var game in games)
        {
            if (MetadataRetryAfter.TryGetValue(game.PlaceId, out var retryAt) &&
                DateTime.UtcNow < retryAt)
                continue;

            try
            {
                if (game.UniverseId == 0)
                {
                    var body = await Http.GetStringAsync(
                        $"https://apis.roblox.com/universes/v1/places/{game.PlaceId}/universe");

                    game.UniverseId = JsonNode.Parse(body)?["universeId"]?.GetValue<long>() ?? 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"解析 {game.PlaceId} 的 universe 失败：{ex.Message}");
            }

            // 名字：先走 games 接口（有代理时可用且是体验正式名），被国家限制时退回 economy 接口
            if (string.IsNullOrEmpty(game.Name))
            {
                if (game.UniverseId > 0)
                    game.Name = await TryGetNameFromGamesApiAsync(game.UniverseId) ?? string.Empty;

                if (string.IsNullOrEmpty(game.Name))
                    game.Name = await TryGetNameFromEconomyAsync(game.PlaceId) ?? string.Empty;

                if (string.IsNullOrEmpty(game.Name))
                    Logger.Warn($"未能解析 {game.PlaceId} 的游戏名，稍后自动重试");
            }

            if (game.UniverseId > 0 && string.IsNullOrEmpty(game.IconUrl))
            {
                try
                {
                    var cacheDir = Path.Combine(Paths.CacheDir, "icons");
                    Directory.CreateDirectory(cacheDir);

                    var local = Path.Combine(cacheDir, $"{game.UniverseId}.png");

                    if (!File.Exists(local) || new FileInfo(local).Length == 0)
                    {
                        var body = await Http.GetStringAsync(
                            "https://thumbnails.roblox.com/v1/games/icons" +
                            $"?universeIds={game.UniverseId}&size=150x150&format=Png&isCircular=false");

                        var remote = JsonNode.Parse(body)?["data"]?[0]?["imageUrl"]?.ToString() ?? "";

                        if (!string.IsNullOrEmpty(remote))
                        {
                            var bytes = await Http.GetByteArrayAsync(remote);
                            if (bytes.Length > 0) await File.WriteAllBytesAsync(local, bytes);
                        }
                    }

                    if (File.Exists(local))
                        game.IconUrl = local;
                }
                catch (Exception ex)
                {
                    Logger.Warn($"下载 {game.PlaceId} 图标失败：{ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(game.Name) || string.IsNullOrEmpty(game.IconUrl))
                MetadataRetryAfter[game.PlaceId] = DateTime.UtcNow.AddMinutes(5);
            else
                MetadataRetryAfter.Remove(game.PlaceId);
        }
    }

    private static async Task<string?> TryGetNameFromGamesApiAsync(long universeId)
    {
        try
        {
            var body = await Http.GetStringAsync(
                $"https://games.roblox.com/v1/games?universeIds={universeId}");

            return JsonNode.Parse(body)?["data"]?[0]?["name"]?.ToString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// games.roblox.com 在部分国家会返回 403（This API is unavailable in your country），
    /// economy 的 asset details 仍可访问，Name 字段就是该 place 的名字。
    /// </summary>
    private static async Task<string?> TryGetNameFromEconomyAsync(long placeId)
    {
        try
        {
            var body = await Http.GetStringAsync(
                $"https://economy.roblox.com/v2/assets/{placeId}/details");

            return JsonNode.Parse(body)?["Name"]?.ToString();
        }
        catch
        {
            return null;
        }
    }
}
