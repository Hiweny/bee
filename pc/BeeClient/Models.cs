using System.Text.Json.Serialization;

namespace BeeClient;

public sealed class DeviceData
{
    public string DeviceId { get; set; } = "";
    public string InstallDate { get; set; } = "";
    public string Code { get; set; } = "EA67IO";
}

public sealed class SessionData
{
    public string Account { get; set; } = "";
    public string PasswordEnc { get; set; } = "";
    [JsonIgnore] public string Password { get; set; } = "";
    public string Token { get; set; } = "";
    public string Uid { get; set; } = "";
    public int Level { get; set; }
    public string LevelName { get; set; } = "";
    public int EndTime { get; set; }
    public long ExpireTime { get; set; }
    public bool Unlimit { get; set; }
    public bool AutoConnect { get; set; }
    public int AreaId { get; set; } = -1;
    public int NodeId { get; set; } = -1;
    public string NodeName { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string InstallDate { get; set; } = "";
    public string Code { get; set; } = "EA67IO";
    public List<NodeRegion> Regions { get; set; } = new();
}

public sealed class UserProfile
{
    public string Account { get; set; } = "";
    public int Level { get; set; }
    public string LevelName { get; set; } = "";
    public int EndTime { get; set; }
    public bool Unlimit { get; set; }
}

public sealed class NodeRegion
{
    public int Cid { get; set; }
    public string Name { get; set; } = "";
    public int Open { get; set; }
    public List<NodeItem> Nodes { get; set; } = new();
}

public sealed class NodeItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Enable { get; set; } = 1;
    public string EnableDesc { get; set; } = "";
}

public sealed class VmessNode
{
    public string Address { get; set; } = "";
    public int Port { get; set; }
    public string Uuid { get; set; } = "";
    public int AlterId { get; set; }
    public string Host { get; set; } = "";
    public string Path { get; set; } = "/";
    public string Network { get; set; } = "ws";
    public string Security { get; set; } = "tls";
    public string Sni { get; set; } = "";
    public string Remarks { get; set; } = "";
    public string Raw { get; set; } = "";
}
