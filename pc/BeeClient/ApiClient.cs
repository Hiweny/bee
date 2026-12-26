using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BeeClient;

public class ApiException : Exception
{
    public int Code { get; }
    public ApiException(string message, int code = -1) : base(message) { Code = code; }
}

public sealed class TokenExpiredException : ApiException
{
    public TokenExpiredException(string message = "登录已过期") : base(message, 1003) { }
}

/// <summary>服务器返回了占位节点（1.1.1.1），说明请求被判定异常（常见原因：系统时间偏差过大）。</summary>
public sealed class DummyNodeException : ApiException
{
    public DummyNodeException(string message) : base(message, -2) { }
}

public sealed class ApiClient : IDisposable
{
    private const string AesKey = "ks9KUrbWJj46AftX";
    private const string SignSalt = "954d976c3c9fd5e5c63dab4016cc12da";
    private const string CertSha1 = "61ed377e85d386a8dfee6b864bd85b0bfaa5af81";
    private const string AppVersion = "4.17641.36383";
    private const string PackageName = "com.honeybee.mf1764136383";
    private const string DefaultCode = "EA67IO";

    private static readonly string[] PrimaryDomains =
    {
        "https://www.mb33of.cc:20000",
        "https://www.mn8lgf.cc:20000",
        "https://www.m60hxf.cc:20000",
    };

    private static readonly string[] BackupDomains =
    {
        "https://www.mrifqf.cc:20000",
        "https://www.mjpsef.info:20000",
        "https://www.minysf.info:20000",
    };

    private readonly HttpClient _http;
    private readonly string[] _primaryDomains;
    private readonly string[] _backupDomains;
    private readonly string _certSha1;
    private readonly string _appVersion;
    private DateTimeOffset? _serverDate;
    private string _activeDomain = PrimaryDomains[0];

    /// <summary>服务器时间与本地时间的差值（秒，正数表示本地时间比服务器快）。</summary>
    public double ServerClockSkewSeconds =>
        _serverDate.HasValue ? (DateTimeOffset.UtcNow - _serverDate.Value).TotalSeconds : 0;

    public ApiClient(string certSha1Override = null, string appVersionOverride = null)
    {
        _certSha1 = string.IsNullOrEmpty(certSha1Override) ? CertSha1 : certSha1Override;
        _appVersion = string.IsNullOrEmpty(appVersionOverride) ? AppVersion : appVersionOverride;
        _primaryDomains = PrimaryDomains;
        _backupDomains = BackupDomains;
        string envBase = Environment.GetEnvironmentVariable("BEE_API_BASE");
        if (!string.IsNullOrEmpty(envBase))
        {
            string b = envBase.TrimEnd('/');
            _primaryDomains = new[] { b };
            _backupDomains = new[] { b };
        }
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
            UseProxy = false, // 自身接口请求始终直连，绝不经过客户端自己开启的系统代理
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        string envProxy = Environment.GetEnvironmentVariable("BEE_API_PROXY");
        if (!string.IsNullOrEmpty(envProxy))
        {
            handler.Proxy = new WebProxy(envProxy);
            handler.UseProxy = true;
        }
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(14) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Dalvik/2.1.0 (Linux; U; Android 13; Pixel 7 Build/TQ3A.230805.001)");
    }

    public void Dispose() => _http.Dispose();

    /* ------------------------------------------------------------------ */
    /* low level                                                           */
    /* ------------------------------------------------------------------ */

    private static string Md5Hex(string s)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(s));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    private static string Decrypt(string base64)
    {
        try
        {
            var raw = Convert.FromBase64String(base64.Trim());
            using var aes = Aes.Create();
            aes.Key = Encoding.UTF8.GetBytes(AesKey);
            aes.IV = Encoding.UTF8.GetBytes(AesKey);
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None;
            using var dec = aes.CreateDecryptor();
            var plain = dec.TransformFinalBlock(raw, 0, raw.Length);
            return Encoding.UTF8.GetString(plain).TrimEnd('\0', ' ', '\r', '\n');
        }
        catch
        {
            return "";
        }
    }

    private static string Md5HexUpper(string s) => Md5Hex(s).ToUpperInvariant();

    public static string DeviceIdForNewInstall()
    {
        var rnd = RandomNumberGenerator.GetBytes(8);
        return Convert.ToHexString(rnd).ToLowerInvariant();
    }

    public static string DefaultLoginCode => DefaultCode;

    /// <summary>Build the common query string (starts with '&'), mirroring CommUrlApi.getCommParams.</summary>
    public string Comm(SessionData s)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string dev = s.DeviceId;
        string date = string.IsNullOrEmpty(s.InstallDate) ? DateTime.Now.ToString("yyyy-MM-dd") : s.InstallDate;
        string code = string.IsNullOrEmpty(s.Code) ? DefaultCode : s.Code;
        string apps = Md5Hex(_certSha1 + dev);
        string kbox = Kbox.Compute(dev, t);
        if (Environment.GetEnvironmentVariable("BEE_FAKE_KBOX") == "1") kbox = "FAKEkboxFAKEkboxFAKE==";
        string isvip = s.Level >= 2 ? "true" : "false";
        string unlimit = s.Unlimit ? "true" : "false";
        string tok = s.Token ?? "";
        return $"&proto=v7&platform=android&core=5.12.1&lite=5.29.4&ver={_appVersion}&deviceid={dev}&unicode={dev}" +
               $"&t={t}&code={code}&recomm_code=&f={date}&install={date}&token={tok}&package={PackageName}" +
               $"&isvip={isvip}&unlimit={unlimit}&apps={apps}&kbox={kbox}";
    }

    private async Task<string> GetRawWithFallbackAsync(string pathAndQuery, CancellationToken ct)
    {
        var seen = new HashSet<string>();
        var order = new List<string>();
        void Add(string d) { if (seen.Add(d)) order.Add(d); }
        Add(_activeDomain);
        foreach (var d in _primaryDomains) Add(d);
        foreach (var d in _backupDomains) Add(d);
        Exception last = null;
        foreach (var d in order)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var resp = await _http.GetAsync(d + pathAndQuery, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                if (resp.Headers.Date.HasValue) _serverDate = resp.Headers.Date.Value;
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(body)) continue;
                _activeDomain = d;
                return body;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }
        if (last != null) throw new ApiException("无法连接服务器，请检查网络或稍后重试");
        throw new ApiException("服务器未返回数据，请稍后重试");
    }

    /* ------------------------------------------------------------------ */
    /* API                                                                 */
    /* ------------------------------------------------------------------ */

    public async Task<UserProfile> LoginAsync(SessionData s, string account, string password, CancellationToken ct = default)
    {
        s.Account = account;
        s.Token = "";
        string sign = Md5Hex(account + password + SignSalt);
        string path = "/myapi/eapilogin?" + Comm(s) +
                      "&phone=" + Uri.EscapeDataString(account) +
                      "&passwd=" + Uri.EscapeDataString(password) +
                      "&ver_code=&sign=" + sign;
        string raw = await GetRawWithFallbackAsync(path, ct).ConfigureAwait(false);
        string text = Decrypt(raw);
        if (string.IsNullOrEmpty(text)) throw new ApiException("登录响应解析失败");
        using var doc = ParseObject(text, "登录响应格式异常");
        var root = doc.RootElement;
        int code = GetInt(root, "code");
        string msg = GetString(root, "msg");
        if (code != 0)
        {
            throw new ApiException(string.IsNullOrEmpty(msg) ? "登录失败，账号或密码错误" : msg, code);
        }
        s.Token = GetString(root, "token");
        s.Uid = GetString(root, "uid");
        s.Level = GetInt(root, "level");
        s.LevelName = GetString(root, "level_name");
        s.EndTime = GetInt(root, "endtime");
        s.ExpireTime = GetLong(root, "expire_time");
        if (string.IsNullOrEmpty(s.Token)) throw new ApiException("登录失败：服务器未返回凭证");
        return new UserProfile
        {
            Account = account,
            Level = s.Level,
            LevelName = s.LevelName,
            EndTime = s.EndTime,
            Unlimit = s.Unlimit,
        };
    }

    public async Task<UserProfile> RefreshProfileAsync(SessionData s, CancellationToken ct = default)
    {
        string path = "/myapi/eapiuserinfo?" + Comm(s);
        string raw = await GetRawWithFallbackAsync(path, ct).ConfigureAwait(false);
        string text = Decrypt(raw);
        if (string.IsNullOrEmpty(text)) throw new ApiException("用户信息解析失败");
        using var doc = ParseObject(text, "用户信息格式异常");
        var root = doc.RootElement;
        int code = GetInt(root, "code");
        if (code == 1003) throw new TokenExpiredException(GetString(root, "msg"));
        if (code != 0) throw new ApiException(GetString(root, "msg") is { Length: > 0 } m ? m : "获取用户信息失败", code);
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            s.Level = GetInt(info, "level", s.Level);
            string ln = GetString(info, "level_name");
            if (!string.IsNullOrEmpty(ln)) s.LevelName = ln;
            s.EndTime = GetInt(info, "endtime", s.EndTime);
            string ac = GetString(info, "code");
            if (!string.IsNullOrEmpty(ac)) s.Code = ac;
        }
        if (root.TryGetProperty("code_info", out var ci) && ci.ValueKind == JsonValueKind.Object)
        {
            if (ci.TryGetProperty("unlimit", out _)) s.Unlimit = GetInt(ci, "unlimit") == 1;
            string c = GetString(ci, "code");
            if (!string.IsNullOrEmpty(c)) s.Code = c;
        }
        return new UserProfile
        {
            Account = s.Account,
            Level = s.Level,
            LevelName = s.LevelName,
            EndTime = s.EndTime,
            Unlimit = s.Unlimit,
        };
    }

    public async Task<List<NodeRegion>> FetchRegionsAsync(SessionData s, CancellationToken ct = default)
    {
        string path = "/myapi/apinodelist?level=" + Math.Max(1, s.Level) + Comm(s);
        string raw = await GetRawWithFallbackAsync(path, ct).ConfigureAwait(false);
        string text = raw;
        if (text.StartsWith("{") == false)
        {
            string dec = Decrypt(raw);
            if (dec.StartsWith("{")) text = dec;
        }
        using var doc = ParseObject(text, "线路列表格式异常");
        var regions = new List<NodeRegion>();
        if (doc.RootElement.TryGetProperty("res", out var res) && res.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in res.EnumerateArray())
            {
                var reg = new NodeRegion
                {
                    Cid = GetInt(r, "cid"),
                    Name = GetString(r, "cname"),
                    Open = GetInt(r, "open", 2),
                };
                if (r.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (var n in data.EnumerateArray())
                    {
                        reg.Nodes.Add(new NodeItem
                        {
                            Id = GetInt(n, "id"),
                            Name = GetString(n, "name"),
                            Enable = GetInt(n, "enable", 1),
                            EnableDesc = GetString(n, "enable_desc"),
                        });
                    }
                }
                if (reg.Nodes.Count > 0) regions.Add(reg);
            }
        }
        if (regions.Count == 0) throw new ApiException("未获取到可用线路");
        s.Regions = regions;
        return regions;
    }

    public async Task<VmessNode> FetchNodeAsync(SessionData s, int areaId, CancellationToken ct = default)
    {
        string path = "/api/evmess?" + Comm(s) + "&area=" + areaId;
        string raw = await GetRawWithFallbackAsync(path, ct).ConfigureAwait(false);
        string text = Decrypt(raw);
        if (string.IsNullOrEmpty(text) || !text.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
            throw new ApiException("节点配置获取失败，请更换线路重试");
        string b64 = text.Substring("vmess://".Length).Trim();
        int pad = (4 - b64.Length % 4) % 4;
        b64 += new string('=', pad);
        byte[] payload;
        try { payload = Convert.FromBase64String(b64); }
        catch { throw new ApiException("节点配置解码失败"); }
        using var doc = ParseObject(Encoding.UTF8.GetString(payload), "节点配置格式异常");
        var j = doc.RootElement;
        var node = new VmessNode
        {
            Address = GetString(j, "add"),
            Port = GetInt(j, "port"),
            Uuid = GetString(j, "id"),
            AlterId = GetInt(j, "aid"),
            Host = GetString(j, "host"),
            Path = GetString(j, "path"),
            Network = GetString(j, "net"),
            Security = GetString(j, "tls"),
            Sni = GetString(j, "sni"),
            Remarks = GetString(j, "ps"),
            Raw = text,
        };
        if (string.IsNullOrEmpty(node.Address) || node.Port <= 0 || string.IsNullOrEmpty(node.Uuid))
            throw new ApiException("节点配置不完整");
        // 服务端在请求校验不通过（典型是本地时间偏差过大）时会返回固定的占位配置：1.1.1.1 / www.google.com / aid=64
        bool isDummy = node.Address == "1.1.1.1" ||
                       string.Equals(node.Host, "www.google.com", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(node.Path, "/footers", StringComparison.Ordinal);
        if (isDummy)
        {
            double skew = ServerClockSkewSeconds;
            string hint = Math.Abs(skew) >= 15
                ? $"当前电脑时间与服务器相差约 {Math.Round(skew)} 秒"
                : "请检查电脑的系统日期/时间是否准确";
            throw new DummyNodeException("服务器返回了占位节点（1.1.1.1），未获取到真实线路。" + hint + "；同步 Windows 系统时间后重试。");
        }
        if (string.IsNullOrEmpty(node.Network)) node.Network = "ws";
        if (string.IsNullOrEmpty(node.Path)) node.Path = "/";
        if (string.Equals(node.Security, "none", StringComparison.OrdinalIgnoreCase)) node.Security = "";
        return node;
    }

    /* ------------------------------------------------------------------ */
    /* json helpers                                                        */
    /* ------------------------------------------------------------------ */

    private static JsonDocument ParseObject(string text, string error)
    {
        try
        {
            var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                throw new ApiException(error);
            }
            return doc;
        }
        catch (JsonException)
        {
            throw new ApiException(error);
        }
    }

    public static string GetString(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "",
        };
    }

    public static int GetInt(JsonElement e, string name, int def = 0)
    {
        string s = GetString(e, name);
        return int.TryParse(s, out int v) ? v : def;
    }

    public static long GetLong(JsonElement e, string name, long def = 0)
    {
        string s = GetString(e, name);
        return long.TryParse(s, out long v) ? v : def;
    }
}
