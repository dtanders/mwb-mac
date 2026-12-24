# mwb-mac

A [Mouse Without Borders](https://learn.microsoft.com/windows/powertoys/mouse-without-borders) client for macOS.
It lets a Mac join a PowerToys Mouse Without Borders setup: Windows machines can control the
Mac with their keyboard and mouse, and the Mac can control them.

It is a plain .NET console app. It needs no Xcode, Xamarin or native code; it calls CoreGraphics,
CoreFoundation and AppKit directly.

## What works

- The current PowerToys protocol: the authenticated AES-GCM channel (PBKDF2-SHA512 key
  derivation), package framing, and machine identification.
- Being controlled from Windows: mouse movement (absolute and "move mouse relatively" mode),
  buttons including back/forward, double clicks, drags, vertical and horizontal wheel, keyboard.
- Controlling Windows from the Mac: move the cursor off the edge of the screen toward the
  Windows machine. The Mac cursor is hidden and parked while you are on Windows.
- The machine layout (matrix), including two-row and wrap-around layouts. It is taken from
  the Windows machine automatically.
- Clipboard text in both directions (up to 1 MB compressed).
- "Awake" packages keep the Mac's display awake when the Windows side asks for it.

Not supported: file, image and large clipboard transfer, drag and drop of files between machines,
the Windows hotkeys (lock all machines, switch by Ctrl+Alt+F1..F4), and screen capture.

## Requirements

- macOS 10.15 or later (Intel or Apple silicon)
- .NET 10 (`dotnet --version`)
- PowerToys with Mouse Without Borders on the Windows machine(s), a recent version that uses the
  authenticated protocol (the one in `../powertoys` here). Older versions refuse the connection
  and mwb-mac logs a "older protocol" warning.

## Install from a release

Releases have self-contained binaries that don't need .NET installed. Download
`mwb-mac-osx-arm64.tar.gz` (Apple silicon) or `mwb-mac-osx-x64.tar.gz` (Intel), then:

```sh
mkdir -p ~/Applications/mwb-mac
tar -xzf mwb-mac-osx-arm64.tar.gz -C ~/Applications/mwb-mac
xattr -d com.apple.quarantine ~/Applications/mwb-mac/mwb-mac   # not notarized; clears the Gatekeeper block
~/Applications/mwb-mac/mwb-mac --key 'THE-SECURITY-KEY' --peer WINDOWS-NAME
```

The binary is only ad-hoc signed, so macOS treats each new version as a new app: grant the
permissions again after upgrading.

To publish a release, push a version tag: `git tag v0.1.0 && git push origin v0.1.0`. The
GitHub workflow runs the tests against the latest PowerToys sources, builds both architectures
on a macOS runner and attaches them to the release.

## Setup

1. **On Windows**, open PowerToys > Mouse Without Borders and turn it on. Copy the **security key**
   (generate a new one if there is none) and note the **machine name**.

2. **On the Mac**, run:

   ```sh
   cd src/MwbMac
   dotnet run -c Release -- --key 'THE-SECURITY-KEY' --peer WINDOWS-NAME
   ```

   `--peer` takes a machine name or IP address. Use the IP address if the name doesn't resolve
   from the Mac. The options are saved to `~/.config/mwb-mac/config.json`, so afterwards plain
   `dotnet run -c Release` is enough.

3. **Grant permissions.** macOS asks for them on first run; if it doesn't, add the app that runs
   mwb-mac (Terminal, iTerm, or the published `mwb-mac` binary) in
   System Settings > Privacy & Security:
   - **Accessibility** - needed to move the cursor and type (being controlled), and for the event tap.
   - **Input Monitoring** - needed to capture the Mac's keyboard (controlling Windows).

   Restart mwb-mac after granting them.

4. **Arrange the machines on Windows.** Once the Mac connects, it appears in the PowerToys
   layout; drag it to where it physically sits relative to the Windows screen. The Mac picks up
   the layout automatically. If Windows can't reach the Mac by name, add a line
   `MAC-NAME 192.168.x.y` to *IP address mapping* in the PowerToys settings.

The Mac announces its short host name (for example `Davids-MacBook-Pro`). Use `--name` to pick
another one; it must be at most 32 characters and is what Windows shows in the layout.

### Bring the cursor back

Press **Control+Option+Command+M** at any time to bring the cursor back to the Mac. It also
returns automatically if the connection to the machine you are controlling drops.

### Run it in the background

Publish a binary and run it from a LaunchAgent:

```sh
dotnet publish src/MwbMac -c Release -r osx-arm64 --self-contained false -o ~/Applications/mwb-mac
```

(`osx-x64` on Intel Macs.) Then create `~/Library/LaunchAgents/com.github.mwb-mac.plist`:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>com.github.mwb-mac</string>
  <key>ProgramArguments</key>
  <array><string>/Users/YOU/Applications/mwb-mac/mwb-mac</string></array>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>StandardErrorPath</key><string>/tmp/mwb-mac.log</string>
</dict>
</plist>
```

and load it with `launchctl load ~/Library/LaunchAgents/com.github.mwb-mac.plist`. Grant the
permissions to the `mwb-mac` binary itself in this case.

## Configuration

`~/.config/mwb-mac/config.json` (created on first run, readable only by you because it holds
the key):

| Setting | Default | Meaning |
| --- | --- | --- |
| `machineName` | short host name | Name announced to the other machines |
| `machineId` | random | Identifies this Mac in the protocol |
| `securityKey` | | The key from PowerToys |
| `port` | `15100` | Base port; messages use `port + 1` (15101), as in PowerToys |
| `peers` | `[]` | Machines to connect to (`name`, `ip`, or `host:port`) |
| `matrix` | auto | The four layout slots; overwritten when Windows sends its layout |
| `matrixOneRow` / `matrixCircle` | `true` / `false` | Layout shape and wrap-around |
| `swapControlAndCommand` | `true` | Windows Ctrl acts as Command on the Mac (and Command as Ctrl on Windows); the Windows key maps to Control |
| `shareClipboard` | `true` | Share clipboard text |
| `enableControl` | `true` | Capture the Mac's input so it can control other machines (`--no-control` to only be controlled) |
| `scrollLinesPerNotch` | `3` | Lines scrolled on the Mac per Windows wheel notch |
| `invertScroll` | `false` | Reverse wheel direction for input from Windows |
| `hideCursorWhenRemote` | `true` | Hide the Mac cursor while controlling another machine |

Run with `--verbose` to see the packages exchanged, and `--help` for all options.

If the log says **security key mismatch**, the keys differ: copy the key again (it is case
sensitive). Generating a new key in PowerToys changes it.

## Tests

`tests/MwbMac.InteropTests` compiles the PowerToys reference implementation (`AuthenticatedStream.cs`,
`DATA.cs`, `Encryption.cs`, ...) straight from a PowerToys checkout at `../powertoys` and checks
mwb-mac against it: byte layout of every package type, the key fingerprint, the encrypted
handshake in both directions over TCP, wrong-key detection, clipboard encoding, and an end-to-end
session where a simulated Windows machine controls the Mac and the Mac controls it back.

```sh
dotnet test                              # PowerToys checkout at ../powertoys
dotnet test -p:PowerToysRoot=/path/to/PowerToys
```

The tests run on any OS. On other operating systems than macOS the app itself runs headless:
it connects and logs the input it would replay, which is useful for checking keys and connectivity.

## Layout of the code

- `src/MwbMac/Protocol` - packages, framing, the authenticated stream, clipboard encoding
- `src/MwbMac/Network` - connections and the connection manager
- `src/MwbMac/Core` - the session state machine, machine layout and pool
- `src/MwbMac/Platform/Mac` - Quartz event injection and capture, displays, pasteboard, key mapping
