using System.Security.Cryptography;
using MwbMac;
using MwbMac.Core;
using MwbMac.Platform;
using MwbMac.Platform.Mac;

const string Usage = """
    mwb-mac - a Mouse Without Borders (PowerToys) client for macOS

    Usage: mwb-mac [options]

      --key <key>        Security key from PowerToys > Mouse Without Borders on Windows
      --peer <host>      Windows machine to connect to (name or IP; repeatable)
      --name <name>      Name this Mac announces (default: short host name)
      --config <path>    Configuration file (default: ~/.config/mwb-mac/config.json)
      --no-control       Only be controlled; do not capture this Mac's keyboard and mouse
      --no-clipboard     Do not share clipboard text
      --no-swap          Keep Ctrl as Control (default maps Windows Ctrl to Command)
      --verbose          Log protocol details
      --show-config      Print the configuration and exit
      --help             Show this help

    Options given on the command line are saved to the configuration file.
    Press Control+Option+Command+M to bring the cursor back to this Mac at any time.
    """;

string? configPath = null;
string? key = null;
string? name = null;
var peers = new List<string>();
bool? enableControl = null;
bool? shareClipboard = null;
bool? swap = null;
bool showConfig = false;

for (int i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");

    switch (args[i])
    {
        case "--key": key = Next(); break;
        case "--peer": peers.Add(Next()); break;
        case "--name": name = Next(); break;
        case "--config": configPath = Next(); break;
        case "--no-control": enableControl = false; break;
        case "--control": enableControl = true; break;
        case "--no-clipboard": shareClipboard = false; break;
        case "--clipboard": shareClipboard = true; break;
        case "--no-swap": swap = false; break;
        case "--swap": swap = true; break;
        case "--verbose" or "-v": Log.Verbose = true; break;
        case "--show-config": showConfig = true; break;
        case "--help" or "-h":
            Console.WriteLine(Usage);
            return 0;
        default:
            Console.Error.WriteLine($"Unknown option {args[i]}.\n\n{Usage}");
            return 2;
    }
}

Config config = Config.Load(configPath);
bool changed = !File.Exists(config.Path);
if (key != null)
{
    config.SecurityKey = key;
    changed = true;
}

if (name != null)
{
    config.MachineName = name.Trim();
    changed = true;
}

foreach (string peer in peers.Where(p => !config.Peers.Contains(p, StringComparer.OrdinalIgnoreCase)))
{
    config.Peers.Add(peer);
    changed = true;
}

if (enableControl.HasValue)
{
    config.EnableControl = enableControl.Value;
    changed = true;
}

if (shareClipboard.HasValue)
{
    config.ShareClipboard = shareClipboard.Value;
    changed = true;
}

if (swap.HasValue)
{
    config.SwapControlAndCommand = swap.Value;
    changed = true;
}

if (changed)
{
    config.Save();
    Log.Info($"Configuration saved to {config.Path}.");
}

if (showConfig)
{
    Console.WriteLine(File.ReadAllText(config.Path));
    return 0;
}

if (config.NormalizedKey.Length < 16)
{
    Console.Error.WriteLine("A security key is required (at least 16 characters). Copy it from PowerToys > Mouse Without Borders " +
        "on the Windows machine and run:\n\n  mwb-mac --key <key> --peer <windows-machine-name-or-ip>\n");
    return 1;
}

if (config.MachineName.Length is 0 or > 32)
{
    Console.Error.WriteLine("The machine name must be 1 to 32 characters (use --name).");
    return 1;
}

if (!AesGcm.IsSupported)
{
    Console.Error.WriteLine("AES-GCM is not supported by this .NET runtime; use .NET 10 on macOS 10.15 or later.");
    return 1;
}

if (config.Peers.Count == 0)
{
    Log.Warn("No peers configured; waiting for Windows machines to connect to us. Use --peer <host> to dial out.");
}

IPlatform platform = OperatingSystem.IsMacOS() ? new MacPlatform(config) : new HeadlessPlatform();
var session = new Session(config, platform);

var exit = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exit.Set();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => exit.Set();

session.Start();
Log.Info("Running. Press Ctrl+C to quit.");
exit.Wait();

Log.Info("Shutting down.");
session.Dispose();
platform.Dispose();
return 0;
