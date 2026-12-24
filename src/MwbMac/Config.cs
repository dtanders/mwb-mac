using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MwbMac;

internal sealed class Config
{
    public const int MaxMachines = 4;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object saveLock = new();

    [JsonIgnore]
    public string Path { get; private set; } = DefaultPath;

    /// <summary>Name announced to other machines. Must match what the Windows side has in its layout.</summary>
    public string MachineName { get; set; } = DefaultMachineName();

    /// <summary>Random per-install machine id (never 0 or 255).</summary>
    public uint MachineId { get; set; }

    /// <summary>The security key shown in PowerToys &gt; Mouse Without Borders.</summary>
    public string SecurityKey { get; set; } = string.Empty;

    /// <summary>Base TCP port. Messages use Port + 1 (15101 by default).</summary>
    public int Port { get; set; } = 15100;

    /// <summary>Machines to connect to: host names or IP addresses, optionally "host:port".</summary>
    public List<string> Peers { get; set; } = [];

    /// <summary>Machine layout, 4 slots. Updated automatically when the Windows side sends its layout.</summary>
    public string[]? Matrix { get; set; }

    public bool MatrixOneRow { get; set; } = true;

    public bool MatrixCircle { get; set; }

    /// <summary>Map Windows Ctrl to Mac Command (and Windows key to Mac Control), in both directions.</summary>
    public bool SwapControlAndCommand { get; set; } = true;

    /// <summary>Share clipboard text with the other machines.</summary>
    public bool ShareClipboard { get; set; } = true;

    /// <summary>Capture this Mac's keyboard and mouse so it can control other machines.</summary>
    public bool EnableControl { get; set; } = true;

    /// <summary>Lines scrolled on the Mac per wheel notch received from Windows.</summary>
    public int ScrollLinesPerNotch { get; set; } = 3;

    /// <summary>Invert scroll direction for wheel events received from Windows.</summary>
    public bool InvertScroll { get; set; }

    /// <summary>Hide the Mac cursor while controlling another machine.</summary>
    public bool HideCursorWhenRemote { get; set; } = true;

    public static string DefaultPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "mwb-mac", "config.json");

    public static string DefaultMachineName()
    {
        string name;
        try
        {
            name = Dns.GetHostName();
        }
        catch (Exception)
        {
            name = Environment.MachineName;
        }

        // "Davids-MacBook-Pro.local" -> "Davids-MacBook-Pro"
        int dot = name.IndexOf('.');
        if (dot > 0)
        {
            name = name[..dot];
        }

        return name.Length > 32 ? name[..32] : name;
    }

    public static Config Load(string? path)
    {
        path ??= DefaultPath;
        Config config;
        if (File.Exists(path))
        {
            config = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), JsonOptions) ?? new Config();
        }
        else
        {
            config = new Config();
        }

        config.Path = path;
        if (!MachineIds.IsReal(config.MachineId))
        {
            config.MachineId = (uint)RandomNumberGenerator.GetInt32(256, int.MaxValue);
        }

        return config;
    }

    public void Save()
    {
        lock (saveLock)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            string tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, Path, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                // The file holds the security key.
                File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    /// <summary>The key as PowerToys uses it; whitespace is never part of a generated key.</summary>
    [JsonIgnore]
    public string NormalizedKey => new(SecurityKey.Where(c => !char.IsWhiteSpace(c)).ToArray());
}

internal static class MachineIds
{
    public const uint None = 0;
    public const uint All = 255;

    public static bool IsReal(uint id) => id != None && id != All;
}
