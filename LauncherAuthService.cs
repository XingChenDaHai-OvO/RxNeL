using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RxNeL.Accounts;

namespace RxNeL;

public sealed class LauncherAuthSession
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public long ExpiresAtUnix { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string RobloxUsername { get; set; } = string.Empty;
    public long Uid { get; set; }
    public string Title { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public DateTimeOffset ExpiresAt => DateTimeOffset.FromUnixTimeSeconds(ExpiresAtUnix);
}

public sealed class LauncherAuthResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public LauncherAuthSession? Session { get; set; }
}

/// <summary>
/// 启动器账号（Supabase Auth）：用户名 + 密码注册/登录；用户名会映射成内部邮箱。
/// 可选 Roblox 账号只保存在本机 AccountVault，不上传 Roblox 密码。
/// </summary>
public static class LauncherAuthService
{
    private const string SupabaseUrl = "https://tytybaqkrtyqionphxob.supabase.co";
    private const string PublishableKey = "sb_publishable_d7Sc4m5xaWiJP8h2QNAx4w_Qr5jSpXZ";
    private const string EmailDomain = "rxnel.app";

    private static readonly HttpClient Http = CreateClient();

    public static LauncherAuthSession? Current { get; private set; }
    public static bool IsSignedIn => Current is not null;

    public static event Action? Changed;

    public static string SessionPath => Path.Combine(Paths.AppDir, "launcher-account.dat");

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        var proxy = AppSettings.Current.ProxyUrl.Trim();

        if (!string.IsNullOrEmpty(proxy) && Uri.TryCreate(proxy, UriKind.Absolute, out var proxyUri))
            handler.Proxy = new WebProxy(proxyUri);

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("apikey", PublishableKey);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "RxNeL Launcher");
        return client;
    }

    public static async Task<bool> TryRestoreAsync()
    {
        if (Current is not null) return true;

        var saved = LoadSession();

        if (saved is null) return false;

        if (saved.ExpiresAtUnix > DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds())
        {
            Current = saved;
            Changed?.Invoke();

            if (saved.Uid <= 0 || string.IsNullOrEmpty(saved.Title))
                _ = EnrichProfileAndSaveAsync(saved);

            return true;
        }

        var refreshed = await RefreshAsync(saved.RefreshToken).ConfigureAwait(false);

        if (refreshed is not null)
        {
            await EnrichProfileAsync(refreshed).ConfigureAwait(false);
            SaveSession(refreshed);
            Current = refreshed;
            Changed?.Invoke();
            return true;
        }

        ClearSession();
        return false;
    }

    public static async Task<LauncherAuthResult> RegisterAsync(
        string username, string password, string? robloxUsername = null, CancellationToken ct = default)
    {
        var validation = ValidateRegistration(username, password);
        if (validation is not null) return Fail(validation);

        var cleanName = username.Trim();
        var payload = new Dictionary<string, object?>
        {
            ["email"] = EmailFor(cleanName),
            ["password"] = password,
            ["data"] = new Dictionary<string, object?>
            {
                ["username"] = cleanName,
                ["roblox_username"] = robloxUsername?.Trim() ?? string.Empty
            }
        };

        var (status, body) = await SendAsync(HttpMethod.Post, "/auth/v1/signup", payload, ct: ct)
            .ConfigureAwait(false);

        if (!IsSuccess(status))
            return Fail(ErrorText(status, body));

        var session = ParseSession(body, cleanName, robloxUsername);

        if (session is null)
            return Fail("注册已提交，但 Supabase 仍要求邮箱确认；请联系管理员关闭邮箱确认");

        await EnrichProfileAsync(session).ConfigureAwait(false);
        SaveSession(session);
        Current = session;
        Changed?.Invoke();
        return new LauncherAuthResult { Success = true, Message = "注册成功", Session = session };
    }

    public static async Task<LauncherAuthResult> LoginAsync(
        string username, string password, CancellationToken ct = default)
    {
        var validation = ValidateLogin(username, password);
        if (validation is not null) return Fail(validation);

        var cleanName = username.Trim();
        var payload = new Dictionary<string, object?>
        {
            ["email"] = EmailFor(cleanName),
            ["password"] = password
        };

        var (status, body) = await SendAsync(HttpMethod.Post, "/auth/v1/token?grant_type=password", payload, ct: ct)
            .ConfigureAwait(false);

        if (!IsSuccess(status))
            return Fail(ErrorText(status, body));

        var session = ParseSession(body, cleanName, null);

        if (session is null)
            return Fail("登录响应中没有会话，请稍后重试");

        await EnrichProfileAsync(session).ConfigureAwait(false);
        SaveSession(session);
        Current = session;
        Changed?.Invoke();
        return new LauncherAuthResult { Success = true, Message = "登录成功", Session = session };
    }

    public static async Task LogoutAsync()
    {
        var token = Current?.AccessToken;

        if (!string.IsNullOrEmpty(token))
        {
            try
            {
                await SendAsync(HttpMethod.Post, "/auth/v1/logout", null, token).ConfigureAwait(false);
            }
            catch
            {
                // 本地退出优先
            }
        }

        ClearSession();
    }

    public static async Task<LauncherAuthResult> UpdateTitleAsync(string title, CancellationToken ct = default)
    {
        if (Current is null)
            return Fail("请先登录启动器账号");

        var clean = (title ?? string.Empty).Trim();

        if (clean.Length > 16)
            return Fail("称号最多 16 个字符");

        try
        {
            var payload = new Dictionary<string, object?>
            {
                ["title"] = clean,
                ["updated_at"] = DateTimeOffset.UtcNow.ToString("o")
            };

            var path = $"/rest/v1/launcher_profiles?auth_user_id=eq.{Current.UserId}";
            var (status, body) = await SendAsync(HttpMethod.Patch, path, payload, Current.AccessToken, ct)
                .ConfigureAwait(false);

            if (!IsSuccess(status))
                return Fail("称号保存失败：" + ErrorText(status, body));

            Current.Title = clean;
            SaveSession(Current);
            Changed?.Invoke();
            return new LauncherAuthResult { Success = true, Message = "称号已保存", Session = Current };
        }
        catch (Exception ex)
        {
            Logger.Warn($"保存称号失败：{ex.Message}");
            return Fail("称号保存失败，请检查网络后重试");
        }
    }

    public static void ClearSession()
    {
        Current = null;

        try
        {
            if (File.Exists(SessionPath)) File.Delete(SessionPath);
        }
        catch (Exception ex)
        {
            Logger.Warn($"清理启动器账号失败：{ex.Message}");
        }

        Changed?.Invoke();
    }

    private static async Task<LauncherAuthSession?> RefreshAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;

        try
        {
            var payload = new Dictionary<string, object?> { ["refresh_token"] = refreshToken };
            var (status, body) = await SendAsync(HttpMethod.Post, "/auth/v1/token?grant_type=refresh_token", payload)
                .ConfigureAwait(false);

            if (!IsSuccess(status)) return null;

            var session = ParseSession(body, null, null);

            if (session is null) return null;

            var previous = Current ?? LoadSession();

            if (previous is not null)
            {
                if (string.IsNullOrWhiteSpace(session.Username)) session.Username = previous.Username;
                if (string.IsNullOrWhiteSpace(session.RobloxUsername)) session.RobloxUsername = previous.RobloxUsername;
                if (session.Uid <= 0) session.Uid = previous.Uid;
                if (string.IsNullOrEmpty(session.Title)) session.Title = previous.Title;
            }

            return session;
        }
        catch (Exception ex)
        {
            Logger.Warn($"刷新启动器登录态失败：{ex.Message}");
            return null;
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method, string path, object? payload, string? bearer = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, SupabaseUrl + path);

        if (!string.IsNullOrEmpty(bearer))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        if (payload is not null)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        }

        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (response.StatusCode, body);
    }

    private static LauncherAuthSession? ParseSession(string body, string? fallbackUsername, string? robloxUsername)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var access = GetString(root, "access_token");
            var refresh = GetString(root, "refresh_token");

            if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh))
                return null;

            long expiresAt;

            if (root.TryGetProperty("expires_at", out var expiresNode) &&
                expiresNode.ValueKind == JsonValueKind.Number &&
                expiresNode.TryGetInt64(out var seconds))
            {
                expiresAt = seconds;
            }
            else
            {
                var expiresIn = root.TryGetProperty("expires_in", out var inNode) &&
                                inNode.ValueKind == JsonValueKind.Number &&
                                inNode.TryGetInt64(out var inSeconds)
                    ? inSeconds
                    : 3600;

                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expiresIn;
            }

            var userId = string.Empty;
            var username = fallbackUsername ?? string.Empty;
            var email = string.Empty;
            var metadataRoblox = string.Empty;

            if (root.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object)
            {
                userId = GetString(user, "id") ?? string.Empty;
                email = GetString(user, "email") ?? string.Empty;

                if (user.TryGetProperty("user_metadata", out var metadata) &&
                    metadata.ValueKind == JsonValueKind.Object)
                {
                    username = GetString(metadata, "username") ?? username;
                    metadataRoblox = GetString(metadata, "roblox_username") ?? string.Empty;
                }
            }

            return new LauncherAuthSession
            {
                AccessToken = access,
                RefreshToken = refresh,
                ExpiresAtUnix = expiresAt,
                UserId = userId,
                Username = username,
                Email = email,
                RobloxUsername = robloxUsername?.Trim() ?? metadataRoblox
            };
        }
        catch (Exception ex)
        {
            Logger.Warn($"解析启动器账号响应失败：{ex.Message}");
            return null;
        }
    }

    private static async Task EnrichProfileAndSaveAsync(LauncherAuthSession session)
    {
        await EnrichProfileAsync(session).ConfigureAwait(false);
        SaveSession(session);
        Changed?.Invoke();
    }

    private static async Task EnrichProfileAsync(LauncherAuthSession session)
    {
        if (string.IsNullOrEmpty(session.UserId) || string.IsNullOrEmpty(session.AccessToken)) return;

        try
        {
            var path = $"/rest/v1/launcher_profiles?auth_user_id=eq.{session.UserId}" +
                       "&select=uid,username,title&limit=1";
            var (status, body) = await SendAsync(HttpMethod.Get, path, null, session.AccessToken)
                .ConfigureAwait(false);

            if (!IsSuccess(status)) return;

            using var doc = JsonDocument.Parse(body);

            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return;

            var row = doc.RootElement[0];

            if (row.TryGetProperty("uid", out var uidNode) && uidNode.TryGetInt64(out var uid))
                session.Uid = uid;

            if (row.TryGetProperty("title", out var titleNode) && titleNode.ValueKind == JsonValueKind.String)
                session.Title = titleNode.GetString() ?? string.Empty;

            if (row.TryGetProperty("username", out var nameNode) && nameNode.ValueKind == JsonValueKind.String)
            {
                var name = nameNode.GetString();
                if (!string.IsNullOrWhiteSpace(name)) session.Username = name!;
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取启动器资料失败：{ex.Message}");
        }
    }

    private static string? ValidateRegistration(string username, string password)
    {
        var name = username.Trim();

        if (name.Length < 2 || name.Length > 24)
            return "用户名长度需要 2-24 位";

        foreach (var ch in name)
        {
            if (!char.IsLetterOrDigit(ch))
                return "用户名只能包含文字和数字，不能带符号";
        }

        if (password.Length < 6)
            return "密码至少 6 位";

        return null;
    }

    private static string? ValidateLogin(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username))
            return "请填写用户名";

        if (username.Trim().Length > 64)
            return "用户名过长";

        if (password.Length < 6)
            return "密码至少 6 位";

        return null;
    }

    private static string EmailFor(string username)
    {
        var normalized = username.Trim().ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return "rx_" + Convert.ToHexString(hash).ToLowerInvariant()[..24] + "@" + EmailDomain;
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

    private static string ErrorText(HttpStatusCode status, string body)
    {
        var message = ExtractError(body);

        if (body.Contains("user_already_exists", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("already registered", StringComparison.OrdinalIgnoreCase))
            return "这个用户名已经注册过了，请直接登录";

        if (body.Contains("Invalid login credentials", StringComparison.OrdinalIgnoreCase))
            return "用户名或密码错误";

        if (body.Contains("Email not confirmed", StringComparison.OrdinalIgnoreCase))
            return "邮箱尚未确认，请在 Supabase 配置中关闭邮箱确认";

        if (body.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase))
            return "用户名或密码错误";

        return string.IsNullOrWhiteSpace(message)
            ? $"请求失败（HTTP {(int)status}）"
            : message;
    }

    private static string ExtractError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            foreach (var name in new[] { "msg", "error_description", "message", "error" })
            {
                var value = GetString(root, name);
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }

            if (root.TryGetProperty("error_code", out var code) && code.ValueKind == JsonValueKind.String)
                return code.GetString() ?? string.Empty;
        }
        catch
        {
            // 非 JSON
        }

        return body.Length > 180 ? body[..180] : body;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static void SaveSession(LauncherAuthSession session)
    {
        try
        {
            Directory.CreateDirectory(Paths.AppDir);
            var json = JsonSerializer.Serialize(session);
            File.WriteAllText(SessionPath, Dpapi.Protect(json));
        }
        catch (Exception ex)
        {
            Logger.Warn($"保存启动器账号失败：{ex.Message}");
        }
    }

    private static LauncherAuthSession? LoadSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var json = Dpapi.Unprotect(File.ReadAllText(SessionPath).Trim());
            return JsonSerializer.Deserialize<LauncherAuthSession>(json);
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取启动器账号失败：{ex.Message}");
            return null;
        }
    }

    private static LauncherAuthResult Fail(string message) =>
        new() { Success = false, Message = message };
}
