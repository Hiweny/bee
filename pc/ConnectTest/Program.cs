using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeeClient;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("== node scan test on " + Environment.OSVersion + " ==");
string coresDir = Environment.GetEnvironmentVariable("BEE_CORES_DIR") ?? AppContext.BaseDirectory;
string v5 = Path.Combine(coresDir, "core-v5.exe");

var s = new SessionData { DeviceId = Guid.NewGuid().ToString("N").Substring(0, 16), InstallDate = "2026-12-25" };
using var api = new ApiClient();
await api.LoginAsync(s, "320689", "320689");
try { await api.RefreshProfileAsync(s); }
catch (Exception ex)
{
    Console.WriteLine("refresh1 failed: " + ex.Message + ", relogin...");
    await Task.Delay(2000);
    await api.LoginAsync(s, "320689", "320689");
    try { await api.RefreshProfileAsync(s); } catch (Exception ex2) { Console.WriteLine("refresh2 failed: " + ex2.Message); }
}
Console.WriteLine("device=" + s.DeviceId + " token=" + (s.Token ?? "").Substring(0, Math.Min(8, (s.Token ?? "").Length)));
var regions = await api.FetchRegionsAsync(s);
int[] ids = { 21, 61, 64, 65, 66, 67, 68, 71, 0, 2 };
bool anyOk = false;
foreach (int id in ids)
{
    var item = regions.SelectMany(r => r.Nodes).FirstOrDefault(n => n.Id == id && n.Enable != 0);
    if (item == null) { Console.WriteLine($"node {id} not available"); continue; }
    Console.WriteLine($"\n=== NODE {id} {item.Name} ===");
    try
    {
        var node = await api.FetchNodeAsync(s, id);
        Console.WriteLine($"addr={node.Address}:{node.Port} net={node.Network} sec={node.Security} host={node.Host} path={node.Path} id={node.Uuid} aid={node.AlterId}");
        var res = await RunCoreAsync(v5, BuildV5(node), 30);
        Console.WriteLine($"RESULT {(res.ok ? "SUCCESS" : "FAIL")} | {res.detail}");
        if (res.ok) { anyOk = true; break; }
    }
    catch (Exception ex) { Console.WriteLine("ERR " + ex.GetType().Name + ": " + ex.Message); }
}
Console.WriteLine("\n===== NODE SCAN DONE anyOk=" + anyOk + " =====");
return anyOk ? 0 : 2;


static Dictionary<string, object> BuildStream(VmessNode node)
{
    string network = string.IsNullOrWhiteSpace(node.Network) ? "ws" : node.Network.Trim().ToLowerInvariant();
    bool useTls = string.Equals(node.Security, "tls", StringComparison.OrdinalIgnoreCase);
    var stream = new Dictionary<string, object>
    {
        ["network"] = network,
        ["security"] = useTls ? "tls" : "none",
    };
    if (network == "ws")
    {
        stream["wsSettings"] = new Dictionary<string, object>
        {
            ["path"] = string.IsNullOrEmpty(node.Path) ? "/" : node.Path,
            ["headers"] = new Dictionary<string, string> { ["Host"] = node.Host ?? "" },
        };
    }
    if (useTls)
    {
        stream["tlsSettings"] = new Dictionary<string, object>
        {
            ["allowInsecure"] = true,
            ["serverName"] = string.IsNullOrEmpty(node.Host) ? node.Address : node.Host,
        };
    }
    return stream;
}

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
                            ["users"] = new[] { new Dictionary<string, object> { ["id"] = node.Uuid, ["alterId"] = node.AlterId, ["security"] = "auto", ["level"] = 8 } },
                        },
                    },
                },
                ["streamSettings"] = BuildStream(node),
                ["mux"] = new Dictionary<string, object> { ["enabled"] = false },
            },
            new Dictionary<string, object> { ["tag"] = "direct", ["protocol"] = "freedom", ["settings"] = new Dictionary<string, object>() },
        },
        ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
    };
}

static async Task<(bool ok, string detail)> RunCoreAsync(string core, Dictionary<string, object> cfg, int timeoutSec)
{
    string dir = Path.Combine(Path.GetTempPath(), "bee-scan-" + Guid.NewGuid().ToString("N"));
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
        if (!up || proc.HasExited) { await Task.Delay(300); return (false, "core not listening"); }
        var handler = new SocketsHttpHandler { Proxy = new WebProxy(new Uri("http://127.0.0.1:18109")), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(10), AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
        var sw = Stopwatch.StartNew();
        try
        {
            using var resp = await http.GetAsync("http://www.gstatic.com/generate_204");
            int code = (int)resp.StatusCode;
            string detail = $"gstatic={code} in {sw.ElapsedMilliseconds}ms";
            if (code >= 200 && code < 400)
            {
                try { detail += " | ipinfo=" + (await http.GetStringAsync("http://ipinfo.io/json")).Replace("\n", " "); } catch { }
                return (true, detail);
            }
            return (false, detail + " | " + Tail(log.ToString(), 6));
        }
        catch (Exception ex) { return (false, $"ERR {ex.GetType().Name} after {sw.ElapsedMilliseconds}ms | " + Tail(log.ToString(), 8)); }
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
