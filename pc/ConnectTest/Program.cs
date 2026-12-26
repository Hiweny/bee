using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeeClient;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("== bee API/device matrix test on " + Environment.OSVersion + " ==");

string coresDir = Environment.GetEnvironmentVariable("BEE_CORES_DIR") ?? AppContext.BaseDirectory;
string v5 = Path.Combine(coresDir, "core-v5.exe");
string xray = Path.Combine(coresDir, "core-xray.exe");

string originalCert = "61ed377e85d386a8dfee6b864bd85b0bfaa5af81"; // 原始 APK 证书
string moddedCert = "ea9e63104946a30f15228596d41d97a7c5d49ddb";   // 当前 bee.apk 签名证书
string officialVer = "4.17641.36383";
string moddedVer = "4.17641.36383-bee.7";

var combos = new List<(string label, string deviceId, string cert, string ver)>
{
    ("16hex + original cert + official ver (当前PC默认)", "0123456789abcdef", originalCert, officialVer),
    ("uuid36 + original cert + official ver", "a1b2c3d4-e5f6-7890-abcd-ef1234567890", originalCert, officialVer),
    ("androidid+serial + original cert", "3f2a9c1b4d5e6f70R58M123ABCD", originalCert, officialVer),
    ("16hex + bee.apk cert + official ver", "0123456789abcdef", moddedCert, officialVer),
    ("uuid36 + bee.apk cert + official ver", "a1b2c3d4-e5f6-7890-abcd-ef1234567890", moddedCert, officialVer),
    ("16hex + original cert + bee.7 ver", "0123456789abcdef", originalCert, moddedVer),
    ("uuid36 + bee.apk cert + bee.7 ver", "a1b2c3d4-e5f6-7890-abcd-ef1234567890", moddedCert, moddedVer),
};

bool anyOk = false;
foreach (var c in combos)
{
    Console.WriteLine($"\n########## COMBO: {c.label} ##########");
    try
    {
        var s = new SessionData { DeviceId = c.deviceId, InstallDate = "2026-12-25" };
        using var api = new ApiClient(c.cert, c.ver);
        await api.LoginAsync(s, "320689", "320689");
        await api.RefreshProfileAsync(s);
        Console.WriteLine($"login ok level={s.Level} unlimit={s.Unlimit} code={s.Code} skew={api.ServerClockSkewSeconds:F1}");
        var regions = await api.FetchRegionsAsync(s);
        var item = regions.SelectMany(r => r.Nodes).FirstOrDefault(n => n.Id == 52 && n.Enable != 0)
                   ?? regions.SelectMany(r => r.Nodes).First(n => n.Enable != 0 && n.Id != 0);
        VmessNode node;
        try { node = await api.FetchNodeAsync(s, item.Id); }
        catch (Exception ex) { Console.WriteLine("fetch node FAIL: " + ex.GetType().Name + ": " + ex.Message); continue; }
        Console.WriteLine($"node={item.Id} addr={node.Address}:{node.Port} host={node.Host} path={node.Path} id={node.Uuid}");
        // 用原始 vmess 字符串再核对
        var cfg = BuildV5(node);
        var res = await RunCoreAsync(v5, cfg);
        Console.WriteLine($"RESULT: {(res.ok ? "SUCCESS" : "FAIL")} | {res.detail}");
        if (res.ok)
        {
            anyOk = true;
            Console.WriteLine("***** WORKS with: " + c.label + " *****");
            break;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("COMBO ERROR: " + ex.GetType().Name + ": " + ex.Message);
    }
}
Console.WriteLine("\n===== DEVICE MATRIX DONE anyOk=" + anyOk + " =====");
return anyOk ? 0 : 2;

static Dictionary<string, object> BuildV5(VmessNode node)
{
    return new Dictionary<string, object>
    {
        ["log"] = new Dictionary<string, object> { ["loglevel"] = "info" },
        ["inbounds"] = new object[]
        {
            new Dictionary<string, object> { ["tag"] = "http", ["listen"] = "127.0.0.1", ["port"] = 18109, ["protocol"] = "http", ["settings"] = new Dictionary<string, object>() },
        },
        ["outbounds"] = new object[]
        {
            new Dictionary<string, object>
            {
                ["tag"] = "proxy",
                ["protocol"] = "vmess",
                ["settings"] = new Dictionary<string, object>
                {
                    ["vnext"] = new[]
                    {
                        new Dictionary<string, object>
                        {
                            ["address"] = node.Address,
                            ["port"] = node.Port,
                            ["users"] = new[]
                            {
                                new Dictionary<string, object> { ["id"] = node.Uuid, ["alterId"] = node.AlterId, ["security"] = "auto", ["level"] = 8 },
                            },
                        },
                    },
                },
                ["streamSettings"] = new Dictionary<string, object>
                {
                    ["network"] = "ws",
                    ["security"] = "tls",
                    ["wsSettings"] = new Dictionary<string, object>
                    {
                        ["path"] = string.IsNullOrEmpty(node.Path) ? "/" : node.Path,
                        ["headers"] = new Dictionary<string, string> { ["Host"] = node.Host ?? "" },
                    },
                    ["tlsSettings"] = new Dictionary<string, object>
                    {
                        ["allowInsecure"] = true,
                        ["serverName"] = string.IsNullOrEmpty(node.Host) ? node.Address : node.Host,
                    },
                },
                ["mux"] = new Dictionary<string, object> { ["enabled"] = false },
            },
            new Dictionary<string, object> { ["tag"] = "direct", ["protocol"] = "freedom", ["settings"] = new Dictionary<string, object>() },
        },
        ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
    };
}

static async Task<(bool ok, string detail)> RunCoreAsync(string core, Dictionary<string, object> cfg)
{
    string dir = Path.Combine(Path.GetTempPath(), "bee-matrix-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    string cfgPath = Path.Combine(dir, "config.json");
    await File.WriteAllTextAsync(cfgPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
    var psi = new ProcessStartInfo { FileName = core, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
    psi.ArgumentList.Add("run"); psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(cfgPath);
    var proc = new Process { StartInfo = psi };
    var log = new StringBuilder();
    proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    try
    {
        proc.Start();
        proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
        bool up = false;
        for (int i = 0; i < 60 && !proc.HasExited; i++)
        {
            try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, 18109); up = true; break; } catch { await Task.Delay(100); }
        }
        if (!up || proc.HasExited) { await Task.Delay(500); return (false, "core not listening; " + Tail(log.ToString(), 8)); }
        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy(new Uri("http://127.0.0.1:18109")),
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            AllowAutoRedirect = false,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        bool ok = false;
        string detail;
        try
        {
            using var resp = await http.GetAsync("http://www.gstatic.com/generate_204");
            ok = (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 400;
            detail = "gstatic=" + (int)resp.StatusCode;
        }
        catch (Exception ex) { detail = "gstatic ERR " + ex.GetType().Name + ": " + ex.Message; }
        if (ok)
        {
            try
            {
                string ip = await http.GetStringAsync("http://ipinfo.io/json");
                detail += " | ipinfo=" + ip.Replace("\n", " ").Replace("\r", " ");
            }
            catch (Exception ex) { detail += " | ipinfo ERR " + ex.Message; }
        }
        else detail += " | " + Tail(log.ToString(), 10);
        return (ok, detail);
    }
    finally
    {
        try { if (!proc.HasExited) proc.Kill(true); } catch { }
        try { proc.WaitForExit(1000); } catch { }
        try { proc.Dispose(); } catch { }
        try { Directory.Delete(dir, true); } catch { }
    }
}

static string Tail(string text, int n)
{
    var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    return string.Join(" || ", lines.Skip(Math.Max(0, lines.Length - n)).Select(x => x.Trim()));
}
