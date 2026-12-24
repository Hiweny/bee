using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BeeClient;

public sealed class ProxyBackup
{
    public string Enable { get; set; }
    public string Server { get; set; }
    public string Override { get; set; }
}

public sealed class AppSettings
{
    public string ThemeMode { get; set; } = "system"; // system | dark | light
}

public static class SessionStore
{
    public static string DataDir
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "bee");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LocalDir
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bee");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SessionPath => Path.Combine(DataDir, "session.json");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string ProxyBackupPath => Path.Combine(LocalDir, "proxy_backup.json");

    private static byte[] AppKey()
    {
        string seed = "bee-pc-v1|" + Environment.MachineName + "|" + Environment.UserName;
        return SHA256.HashData(Encoding.UTF8.GetBytes(seed));
    }

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        try
        {
            using var aes = Aes.Create();
            aes.Key = AppKey();
            aes.GenerateIV();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var enc = aes.CreateEncryptor();
            var data = enc.TransformFinalBlock(Encoding.UTF8.GetBytes(plain), 0, Encoding.UTF8.GetByteCount(plain));
            var outBytes = new byte[aes.IV.Length + data.Length];
            Buffer.BlockCopy(aes.IV, 0, outBytes, 0, aes.IV.Length);
            Buffer.BlockCopy(data, 0, outBytes, aes.IV.Length, data.Length);
            return Convert.ToBase64String(outBytes);
        }
        catch
        {
            return "";
        }
    }

    public static string Unprotect(string enc)
    {
        if (string.IsNullOrEmpty(enc)) return "";
        try
        {
            var all = Convert.FromBase64String(enc);
            if (all.Length < 17) return "";
            using var aes = Aes.Create();
            aes.Key = AppKey();
            var iv = new byte[16];
            Buffer.BlockCopy(all, 0, iv, 0, 16);
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var dec = aes.CreateDecryptor();
            var plain = dec.TransformFinalBlock(all, 16, all.Length - 16);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return "";
        }
    }

    public static SessionData LoadSession()
    {
        SessionData s = null;
        try
        {
            if (File.Exists(SessionPath))
            {
                s = JsonSerializer.Deserialize<SessionData>(File.ReadAllText(SessionPath));
            }
        }
        catch { s = null; }
        s ??= new SessionData();
        s.Password = Unprotect(s.PasswordEnc);
        if (string.IsNullOrEmpty(s.DeviceId) || s.DeviceId.Length != 16)
            s.DeviceId = ApiClient.DeviceIdForNewInstall();
        if (string.IsNullOrEmpty(s.InstallDate))
            s.InstallDate = DateTime.Now.ToString("yyyy-MM-dd");
        if (string.IsNullOrEmpty(s.Code)) s.Code = ApiClient.DefaultLoginCode;
        s.Regions ??= new List<NodeRegion>();
        return s;
    }

    public static void SaveSession(SessionData s)
    {
        try
        {
            s.PasswordEnc = Protect(s.Password ?? "");
            File.WriteAllText(SessionPath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings a)
    {
        try { File.WriteAllText(SettingsPath, JsonSerializer.Serialize(a)); } catch { }
    }

    public static NodeItem FindNode(SessionData s, int id)
    {
        foreach (var r in s.Regions)
            foreach (var n in r.Nodes)
                if (n.Id == id) return n;
        return null;
    }

    public static (NodeItem node, NodeRegion region) FirstEnabledNode(SessionData s)
    {
        foreach (var r in s.Regions)
            foreach (var n in r.Nodes)
                if (n.Enable != 0) return (n, r);
        foreach (var r in s.Regions)
            foreach (var n in r.Nodes)
                return (n, r);
        return (null, null);
    }
}
