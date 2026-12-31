using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RxNeL.Accounts;

namespace RxNeL;

/// <summary>Roblox 好友列表中的一个用户。</summary>
public sealed class FriendEntry
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Display => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;
}

public sealed class FriendCheckResult
{
    public bool FirstRun { get; set; }
    public List<FriendEntry> Friends { get; set; } = new();
    public List<FriendEntry> Removed { get; set; } = new();
    public List<FriendEntry> Added { get; set; } = new();
    public string StatusText { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public sealed class FriendSnapshot
{
    public string Username { get; set; } = string.Empty;
    public List<FriendEntry> Friends { get; set; } = new();
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class FriendMonitorStore
{
    public Dictionary<string, FriendSnapshot> Accounts { get; set; } = new();
}

/// <summary>
/// 好友删除检测：定时读取主账号的 Roblox 公开好友列表并与上次快照比较。
/// 首次运行只建立基准，之后的检查才报告“不再在好友列表中”的人。
/// </summary>
public static class FriendMonitor
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string StorePath => Path.Combine(Paths.AppDir, "friend-monitor.json");
    public static string CookiePath => Path.Combine(Paths.AppDir, "friend-cookie.dat");

    public static string? LoadCookie()
    {
        try
        {
            if (!File.Exists(CookiePath)) return null;

            var value = Dpapi.Unprotect(File.ReadAllText(CookiePath).Trim());
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取 Roblox 好友 Cookie 失败：{ex.Message}");
            return null;
        }
    }

    public static void SaveCookie(string input)
    {
        try
        {
            var cookie = NormalizeCookie(input);

            if (string.IsNullOrEmpty(cookie))
            {
                if (File.Exists(CookiePath)) File.Delete(CookiePath);
                return;
            }

            Directory.CreateDirectory(Paths.AppDir);
            File.WriteAllText(CookiePath, Dpapi.Protect(cookie));
        }
        catch (Exception ex)
        {
            Logger.Warn($"保存 Roblox 好友 Cookie 失败：{ex.Message}");
        }
    }

    public static string NormalizeCookie(string input)
    {
        var value = (input ?? string.Empty).Trim().Trim('"');

        if (value.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
            value = value[7..].Trim();

        var marker = value.IndexOf(".ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase);

        if (marker >= 0)
        {
            value = value[(marker + ".ROBLOSECURITY=".Length)..];

            var end = value.IndexOf(';');
            if (end >= 0) value = value[..end];
        }

        if (value.StartsWith("ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase))
            value = value["ROBLOSECURITY=".Length..];

        return value.Trim().Trim('"');
    }

    public static async Task<FriendCheckResult> CheckAsync(AccountRecord account, CancellationToken ct = default)
    {
        if (account.UserId <= 0)
        {
            return new FriendCheckResult
            {
                Error = "主账号没有 Roblox ID，请先到「账号」页重新验证用户名",
                StatusText = "检查失败：主账号没有 Roblox ID"
            };
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            List<FriendEntry> friends;

            try
            {
                friends = await FetchFriendsAsync(account.UserId, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"好友列表检查失败：{ex.Message}");

                return new FriendCheckResult
                {
                    Error = ex.Message,
                    StatusText = $"好友检查失败：{ex.Message}"
                };
            }

            var store = LoadStore();
            var key = account.UserId.ToString();
            var hasSnapshot = store.Accounts.TryGetValue(key, out var previous) && previous is not null;
            var previousFriends = previous?.Friends ?? new List<FriendEntry>();
            var previousIds = previousFriends.Select(f => f.Id).ToHashSet();
            var currentIds = friends.Select(f => f.Id).ToHashSet();

            var removed = hasSnapshot
                ? previousFriends.Where(f => !currentIds.Contains(f.Id)).ToList()
                : new List<FriendEntry>();

            var added = hasSnapshot
                ? friends.Where(f => !previousIds.Contains(f.Id)).ToList()
                : new List<FriendEntry>();

            store.Accounts[key] = new FriendSnapshot
            {
                Username = account.Username,
                Friends = friends,
                UpdatedAt = DateTimeOffset.Now
            };

            SaveStore(store);

            var status = !hasSnapshot
                ? $"已建立好友基准：{friends.Count} 位好友"
                : removed.Count > 0
                    ? $"发现 {removed.Count} 位好友不再在你的列表中"
                    : "好友列表没有变化";

            if (removed.Count > 0)
                Logger.Info($"好友变动：{account.Username} 有 {removed.Count} 位好友不再在列表中：{string.Join("、", removed.Select(f => f.Display))}");

            return new FriendCheckResult
            {
                FirstRun = !hasSnapshot,
                Friends = friends,
                Removed = removed,
                Added = added,
                StatusText = status
            };
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<List<FriendEntry>> FetchFriendsAsync(long userId, CancellationToken ct)
    {
        using var handler = new HttpClientHandler
        {
            UseCookies = false,
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        var proxy = AppSettings.Current.ProxyUrl.Trim();

        if (!string.IsNullOrEmpty(proxy) && Uri.TryCreate(proxy, UriKind.Absolute, out var proxyUri))
            handler.Proxy = new WebProxy(proxyUri);

        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.roblox.com");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.roblox.com/");

        var result = new List<FriendEntry>();
        string? cursor = null;
        var cookie = LoadCookie() ?? string.Empty;

        // 登录态接口通常也是 Roblox 下发 Cookie 轮换的位置；先验证一次并把新 Cookie 接住。
        using (var authRequest = new HttpRequestMessage(HttpMethod.Get,
                   "https://users.roblox.com/v1/users/authenticated"))
        {
            var auth = await SendWithCookieAsync(client, authRequest, cookie, ct).ConfigureAwait(false);
            cookie = auth.Cookie;

            using var authResponse = auth.Response;
            var authBody = await authResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!authResponse.IsSuccessStatusCode)
            {
                if (authResponse.StatusCode == HttpStatusCode.Unauthorized)
                {
                    if (string.IsNullOrEmpty(cookie))
                    {
                        throw new InvalidOperationException(
                            "Roblox 好友接口需要登录 Cookie，请在 设置 → 好友提醒 中填入 .ROBLOSECURITY Cookie");
                    }

                    throw new InvalidOperationException(
                        "Roblox 登录 Cookie 已失效（HTTP 401）。Roblox 会定期轮换 Cookie，请重新从浏览器复制当前 .ROBLOSECURITY，保存后再点「立即检查」");
                }

                throw new InvalidOperationException(
                    $"Roblox 登录态检查失败：HTTP {(int)authResponse.StatusCode}{ExtractError(authBody)}");
            }
        }

        for (var page = 0; page < 100; page++)
        {
            var url = $"https://friends.roblox.com/v1/users/{userId}/friends?limit=100";

            if (!string.IsNullOrEmpty(cursor))
                url += $"&cursor={Uri.EscapeDataString(cursor)}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            var sent = await SendWithCookieAsync(client, request, cookie, ct).ConfigureAwait(false);
            cookie = sent.Cookie;
            using var response = sent.Response;

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var detail = ExtractError(body);

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden &&
                    string.IsNullOrEmpty(cookie))
                {
                    throw new InvalidOperationException(
                        "Roblox 好友接口需要登录 Cookie，请在 设置 → 好友提醒 中填入 .ROBLOSECURITY Cookie" + detail);
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    throw new InvalidOperationException(
                        "Roblox 登录 Cookie 已失效（HTTP 401）。Roblox 会定期轮换 Cookie，请重新从浏览器复制当前 .ROBLOSECURITY，保存后再点「立即检查」");
                }

                throw new InvalidOperationException($"Roblox 好友接口 HTTP {(int)response.StatusCode}{detail}");
            }

            using var doc = JsonDocument.Parse(body);

            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Roblox 好友接口返回格式异常");

            foreach (var item in data.EnumerateArray())
            {
                var id = TryGetLong(item, "id");

                if (id <= 0) continue;

                result.Add(new FriendEntry
                {
                    Id = id,
                    Name = TryGetString(item, "name") ?? string.Empty,
                    DisplayName = TryGetString(item, "displayName") ?? string.Empty
                });
            }

            cursor = TryGetString(doc.RootElement, "nextPageCursor");

            if (string.IsNullOrEmpty(cursor)) break;
        }

        return result
            .GroupBy(f => f.Id)
            .Select(g => g.First())
            .ToList();
    }

    private static async Task<(HttpResponseMessage Response, string Cookie)> SendWithCookieAsync(
        HttpClient client, HttpRequestMessage request, string cookie, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(cookie))
            request.Headers.TryAddWithoutValidation("Cookie", $".ROBLOSECURITY={cookie}");

        var response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);

        var rotated = ReadRotatedCookie(response);

        if (!string.IsNullOrEmpty(rotated))
        {
            SaveCookie(rotated);
            cookie = rotated;
            Logger.Info("Roblox 返回了新的 .ROBLOSECURITY，已保存到本机");
        }

        return (response, cookie);
    }

    private static string ExtractError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(body);

            if (doc.RootElement.TryGetProperty("errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array &&
                errors.GetArrayLength() > 0)
            {
                var message = TryGetString(errors[0], "message");
                if (!string.IsNullOrWhiteSpace(message))
                    return "：" + (message.Length > 160 ? message[..160] : message);
            }

            if (doc.RootElement.TryGetProperty("message", out var direct) && direct.ValueKind == JsonValueKind.String)
            {
                var message = direct.GetString();
                if (!string.IsNullOrWhiteSpace(message))
                    return "：" + (message.Length > 160 ? message[..160] : message);
            }
        }
        catch
        {
            // 不是 JSON，忽略正文
        }

        return string.Empty;
    }

    /// <summary>
    /// Roblox 会在 Set-Cookie 里轮换 .ROBLOSECURITY；把新值保存下来，
    /// 否则旧 Cookie 过一段时间就会被判定为未登录。
    /// </summary>
    private static string? ReadRotatedCookie(HttpResponseMessage response)
    {
        foreach (var header in response.Headers)
        {
            foreach (var raw in header.Value)
            {
                var value = raw;

                if (header.Key.Contains("ROBLOSECURITY", StringComparison.OrdinalIgnoreCase))
                {
                    var marker = value.IndexOf(".ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase);

                    if (marker >= 0)
                    {
                        value = value[(marker + ".ROBLOSECURITY=".Length)..];

                        var end = value.IndexOf(';');
                        if (end >= 0) value = value[..end];
                    }

                    var normalized = NormalizeCookie(value);

                    if (normalized.Length > 50)
                        return normalized;
                }
                else if (header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    var marker = value.IndexOf(".ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase);

                    if (marker < 0) continue;

                    value = value[(marker + ".ROBLOSECURITY=".Length)..];

                    var end = value.IndexOf(';');
                    if (end >= 0) value = value[..end];

                    var normalized = NormalizeCookie(value);

                    if (normalized.Length > 50)
                        return normalized;
                }
            }
        }

        return null;
    }

    private static long TryGetLong(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return 0;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            return number;

        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out number)
            ? number
            : 0;
    }

    private static string? TryGetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static FriendMonitorStore LoadStore()
    {
        try
        {
            if (!File.Exists(StorePath)) return new FriendMonitorStore();

            var store = JsonSerializer.Deserialize<FriendMonitorStore>(File.ReadAllText(StorePath));
            store ??= new FriendMonitorStore();
            store.Accounts ??= new Dictionary<string, FriendSnapshot>();

            foreach (var snapshot in store.Accounts.Values)
                snapshot.Friends ??= new List<FriendEntry>();

            return store;
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取好友监控快照失败：{ex.Message}");
            return new FriendMonitorStore();
        }
    }

    private static void SaveStore(FriendMonitorStore store)
    {
        try
        {
            Directory.CreateDirectory(Paths.AppDir);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(store,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Logger.Warn($"保存好友监控快照失败：{ex.Message}");
        }
    }
}
