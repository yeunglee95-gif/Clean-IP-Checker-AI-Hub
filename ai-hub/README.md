# AI Hub · Native Windows edition

Open `Native\AI Hub.exe`. Leave `Native\AI Hub.exe.config` beside it. Keep `apps.json`, `exits.json` and the optional `assets\brand` folder one directory above the executable.

## Add or remove tiles

If this is a fresh checkout, first copy `apps.example.json` to `apps.json`. Existing users should keep their current `apps.json`.

- Drop a local `.exe`, `.lnk` shortcut, `.url` file or HTTPS link anywhere on the main window. You can drag the site link from a browser address bar. To add a browser itself, drag its app shortcut instead.
- Review the resolved destination and choose **Add tile**. You can change the name and group. Type a group such as **Browsers** to create it. **+ Add** also accepts a pasted web address or a file chosen with **Browse**.
- A shortcut imports the app itself. Extra launch arguments such as browser profile selectors are discarded. Use a direct HTTPS link for a specific web page. Avoid URLs containing secret tokens.
- Right-click a tile and choose **Remove from AI Hub** to remove only the tile. The app keeps the previous list in `apps.json.bak` on disk. The list can be edited while TUN is off. Adding a tile never launches it.

## Set up an approved exit

If you already have a private `exits.json`, keep it. For a new installation, copy `exits.example.json` to `exits.json` and replace the example with the actual public IPv4 address of your trusted US exit. The example address below is reserved for documentation.

```json
{
  "exits": [
    { "ip": "203.0.113.10", "label": "My server" }
  ]
}
```

Use one entry per address. AI Hub reloads this file on every check. Only the IP field affects approval. A missing, invalid or empty list prevents launch.

## Read the four results

| Result | Requirement | What to do if blocked |
| --- | --- | --- |
| TUN adapter | An active interface named Mihomo with a local IPv4 address | Open Clash Verge, enable TUN mode, then choose **Check again**. |
| Network route | Windows selects Mihomo for two sample IPv4 destinations and the IP lookup endpoint. A detected global IPv6 route outside the tunnel blocks launch. | Check the selected route and any competing VPN. |
| Public IPv4 | The address returned by IPinfo matches your private list exactly. | Confirm that the intended server is selected. |
| Country | IPinfo returns the US country code. | Check the selected exit and its reported location. |

When a prerequisite fails, later fields can show **Not checked**. An inactive TUN stops the check locally. Once local checks pass, the app contacts [IPinfo](https://ipinfo.io/json) over HTTPS through the tunnel. IPinfo can see the request address. The app checks routing again before accepting the result. An unavailable lookup does not enable launching.

A successful result expires after two minutes. Network address changes invalidate the result when Windows delivers a notification. Each tile click starts a fresh check. These checks sample routes and one service. They cannot establish how every site or application routes traffic, certify DNS or WebRTC privacy, or protect an already running app after a disconnection.

## Changes from the 14-check edition

The four results cover the adapter, routing, approved IP and country. IPv6 routing is folded into the route result when applicable. The country check was previously advisory. Nine standalone checks were removed.

- **Network diagnostics** included the separate core process check, DNS, WebRTC/STUN, exit stability, IP reputation and comparison of Anthropic endpoints.
- **Device settings** included locale, timezone and the font/privacy-flag fingerprint heuristic.

The app no longer offers a manual override. There is no PowerShell launch wrapper, VBS fallback or background service.

## Apps and local data

If you edit `apps.json` by hand, restart to reload it. Keep your own backup before updating. Supported targets include registered Store app IDs, ordinary local executable paths on fixed drives, HTTPS URLs, and the specific terminal tool names `codex` and `claude`. The Add dialog rejects scripts, arbitrary commands and plain HTTP links. Only configure software and links you trust. An unavailable tile means Windows could not resolve a supported target.

`Native\status.txt` contains the latest timestamp, result flags and count of available tiles. The app does not write IP or command histories. Keep any older logs, archives, custom app lists and real addresses private.

## Build from source

On x64 Windows with .NET Framework 4.8, inspect the files and open PowerShell in the `Native` folder. Close any running copy before building in place.

```powershell
.\Build.ps1
```

The build uses the Framework C# compiler and embeds the XAML and icon in `AI Hub.exe`. It requires no third-party packages. The executable is unsigned. Keep antivirus protection enabled. For the prebuilt native executable in this edition, the SHA-256 digest is `B99AF10C206BB5E87869F2A4B1D3FF7D9FEC59E93C4801AE304E8666D7D53C8D`. A local rebuild can produce a different digest.
