using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RxNeL;

public sealed class RecentGame
{
    public long PlaceId { get; set; }
    public long UniverseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string IconUrl { get; set; } = string.Empty;
    public DateTimeOffset LastPlayed { get; set; }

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
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = true })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private static readonly string CacheFile = Path.Combine(Paths.AppDir, "recent.json");

    public static List<RecentGame> Load()
    {
        try
        {
            return File.Exists(CacheFile)
                ? JsonSerializer.Deserialize<List<RecentGame>>(File.ReadAllText(CacheFile)) ?? new()
                : new();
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

    /// <summary>扫描日志，补全名字/图标，返回最新的若干条。</summary>
    public static async Task<List<RecentGame>> RefreshAsync(int take = 14)
    {
        var found = ScanLogs();
        var cached = Load().ToDictionary(g => g.PlaceId);
        var result = new List<RecentGame>();

        foreach (var (placeId, time) in found.OrderByDescending(f => f.Time).Take(take))
        {
            cached.TryGetValue(placeId, out var known);

            result.Add(new RecentGame
            {
                PlaceId = placeId,
                UniverseId = known?.UniverseId ?? 0,
                Name = known?.Name ?? "",
                IconUrl = known?.IconUrl ?? "",
                LastPlayed = time
            });
        }

        var needMeta = result.Where(r => string.IsNullOrEmpty(r.Name) || string.IsNullOrEmpty(r.IconUrl)).ToList();

        if (needMeta.Count > 0)
        {
            await FillMetaAsync(needMeta);
        }

        // 同一个体验可能有多个 placeId（BloxStrike 就是），按名字去重保留最近的一次
        static string Key(RecentGame g)
        {
            if (string.IsNullOrWhiteSpace(g.Name)) return $"#{g.PlaceId}";

            // 去掉「[UPD 🆕]」「[更新]」这类前缀，再按主干名去重
            var core = Regex.Replace(g.Name, @"^\s*(\[[^\]]*\]\s*)+", "").Trim().ToLowerInvariant();

            return core.Length == 0 ? g.Name.ToLowerInvariant() : core;
        }

        var deduped = result
            .GroupBy(Key)
            .Select(g => g.OrderByDescending(x => x.LastPlayed).First())
            .OrderByDescending(g => g.LastPlayed)
            .ToList();

        // 缓存里留出去重后的版本 + 更早的历史
        Save(deduped.Concat(Load().Where(g => deduped.All(d => d.PlaceId != g.PlaceId))).ToList());

        return deduped;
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

                    // 用日志时间戳更准：行首形如 2026-11-16T10:44:57.286Z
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
            try
            {
                if (game.UniverseId == 0)
                {
                    var body = await Http.GetStringAsync(
                        $"https://apis.roblox.com/universes/v1/places/{game.PlaceId}/universe");

                    var node = JsonNode.Parse(body);
                    game.UniverseId = node?["universeId"]?.GetValue<long>() ?? 0;
                }

                if (game.UniverseId == 0) continue;

                if (string.IsNullOrEmpty(game.Name))
                {
                    var body = await Http.GetStringAsync(
                        $"https://games.roblox.com/v1/games?universeIds={game.UniverseId}");

                    var node = JsonNode.Parse(body);
                    game.Name = node?["data"]?[0]?["name"]?.ToString() ?? $"Place {game.PlaceId}";
                }

                if (string.IsNullOrEmpty(game.IconUrl) && game.UniverseId != 0)
                {
                    var cacheDir = Path.Combine(Paths.CacheDir, "icons");
                    Directory.CreateDirectory(cacheDir);

                    var local = Path.Combine(cacheDir, $"{game.UniverseId}.png");

                    if (!File.Exists(local))
                    {
                        var body = await Http.GetStringAsync(
                            "https://thumbnails.roblox.com/v1/games/icons" +
                            $"?universeIds={game.UniverseId}&size=150x150&format=Png&isCircular=false");

                        var remote = JsonNode.Parse(body)?["data"]?[0]?["imageUrl"]?.ToString() ?? "";

                        if (!string.IsNullOrEmpty(remote))
                        {
                            var bytes = await Http.GetByteArrayAsync(remote);
                            await File.WriteAllBytesAsync(local, bytes);
                        }
                    }

                    if (File.Exists(local))
                        game.IconUrl = local;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"补全 {game.PlaceId} 信息失败：{ex.Message}");

                if (string.IsNullOrEmpty(game.Name))
                    game.Name = $"Place {game.PlaceId}";
            }
        }
    }
}
