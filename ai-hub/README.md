# AI Hub · Native Windows edition

Open `Native\AI Hub.exe`. Leave `Native\AI Hub.exe.config` beside it. Keep `apps.json`, `exits.json` and the optional `assets\brand` folder one directory above the executable.

## Window and tiles

AI Hub 1.3.12 has a fixed 986 × 632 window in Windows display units. The rounded window can be moved, minimized and restored. Each page has five columns and two rows. Drag the title area to move the window. A single rounded edge follows Windows display scaling.

The banner is red when launch is blocked or a fresh check is required. It turns green when the required checks pass. An amber triangle on green means you can launch with warnings. The individual cards show green for passed tests, red for blocked tests, amber for warnings or unavailable results, blue for checking or local information, and gray for skipped tests. Select a card to see the explanation. The outline moves and each card keeps its result color.

**Check again** clears the previous results, turns the banner and diagnostic cards blue and shows the current check number. The refresh icon spins when Windows animations are enabled. A manual refresh stays visible for at least 0.85 seconds, even if TUN is off and the local checks finish immediately. The completion time appears beside the check number. The count resets when you reopen AI Hub. Launching a tile still triggers an immediate, separate check without the minimum display time.

On first launch AI Hub copies `apps.example.json` to `apps.json` if the latter is missing. Existing users should keep their current `apps.json`.

- Drop a local `.exe`, `.lnk` shortcut, `.url` file, `.ps1`/`.cmd`/`.bat` command script or HTTPS link anywhere on the main window. You can drag the site link from a browser address bar. To add a browser itself, drag its app shortcut instead. A dropped script is imported as a terminal command and is not run until its tile is launched after a passing check.
- **+ Add** and **Edit tile** let you choose the kind explicitly: **Web page**, **Program**, **Store app**, or **Terminal**. You can set the name, group, note, target and (for terminals) an optional working folder. A shortcut imports the app itself; extra launch arguments such as browser profile selectors are discarded. Use a direct HTTPS link for a specific web page. Avoid URLs containing secret tokens.
- Terminal tiles accept a command, as in the original hub: `claude`, `codex --search`, `ssh server`, a PowerShell command, or an executable selected with **Browse** (for example `& 'C:\Program Files\PowerShell\7\pwsh.exe'`). The optional working folder defaults to your user folder. The command runs in PowerShell inside Windows Terminal and the terminal stays open afterwards. Only configure commands you trust; nothing runs until the check passes and you launch the tile.
- Drag a tile onto another tile to move it to that position. While dragging, move over the **‹** or **›** page arrow to switch page; dropping on a page arrow moves the tile to the start of that page. Use the **≡** menu to move a tile to first or last place, one position earlier or later, choose **Move to page**, or choose **Edit tile**. The order is saved in `apps.json`. Filter by group with the category chips (**All apps**, **Desktop apps**, **Terminals**, **Web consoles**); each chip shows its tile count, and additional groups appear under **More**. Use the page arrows or Page Up and Page Down when you have more than ten tiles.
- Choose **×** on a tile and confirm, or right-click and choose **Remove from AI Hub**. Right-click also opens **Edit tile**. Removing a tile leaves the installed program and its files alone. The app keeps the previous list in `apps.json.bak` on disk. The list can be edited while TUN is off. Adding a tile never launches it.
- Disabled entries left by the old PowerShell edition are hidden. Adding the same target again revives that entry with the new name, group and note instead of creating a duplicate.

## Set up an approved exit

If you already have a private `exits.json`, keep it. A new installation trusts no exits. Choose **Exits**, add the public IPv4 address of your own US exit and choose **Save and check**. The list is saved locally. Configure your connection separately in Clash Verge. The address below is reserved for documentation.

```json
{
  "exits": [
    { "ip": "203.0.113.10", "label": "My server" }
  ]
}
```

You can also use **Exits** to add, label or remove addresses and select **Save and check**. AI Hub validates addresses and keeps at least one. It saves the previous list locally as `exits.json.bak`.

Use one entry per address. AI Hub reloads this file on every check. Only the IP field affects approval. A missing, invalid or empty list prevents launch.

## Read the four main results

| Result | Requirement | What to do if blocked |
| --- | --- | --- |
| TUN adapter | An active Clash Verge/Mihomo TUN interface named **Meta** or **Mihomo** (including the `Meta Tunnel` description) with a local IPv4 address | Open Clash Verge, enable TUN mode, then choose **Check again**. |
| Network route | Windows selects that TUN interface for two sample IPv4 destinations and the IP lookup endpoint. A detected global IPv6 route outside the tunnel blocks launch. | Check the selected route and any competing VPN. |
| Public IPv4 | The address returned by the HTTPS lookup matches your private list exactly. | Confirm that the intended server is selected. |
| Country | The lookup returns the US country code and displays the reported city beside the country (for example, United States · Los Angeles). The city is the lookup provider's approximation. | Check the selected exit and its reported location. |

When a prerequisite fails, later fields can show **Not checked**. An inactive TUN stops the check locally. Once local checks pass, the app contacts [IPinfo](https://ipinfo.io/json) over HTTPS through the tunnel. A failed or incomplete response can trigger a second HTTPS lookup at ifconfig.co. A response reporting a wrong country or an unapproved IP cannot be overridden by that fallback. The app checks routing again before accepting the result. An unavailable lookup does not enable launching.

A passing result stays displayed until you choose **Check again**, click a tile, or Windows reports a network address change. Network address changes invalidate the displayed result when Windows delivers a notification, and each tile click always starts a fresh check before launching. These checks sample routes and specific services. They cannot establish how every site or application routes traffic, certify DNS or WebRTC privacy, or protect an already running app after a disconnection.

## Ten additional diagnostics

Select any result to see an explanation. Local device information remains available with TUN off. Once a valid approved US exit is confirmed, the app also runs the network probes. A skipped or unavailable measurement never counts as a pass.

| Result | Measurement | Launch behavior |
| --- | --- | --- |
| Core process | Checks for a running Mihomo, verge-mihomo or verge-mihomo-alpha process | A missing or unverifiable core blocks launches. |
| IPv6 | Checks for global IPv6 addresses and samples a Windows route if one exists | An observed global route outside the TUN interface blocks launches. |
| DNS | Opens a short-lived [Cleanip.io](https://cleanip.io) DNS probe session, triggers random `dns-prefetch` lookups through the Windows resolver and tunnel-bound HTTPS fetch attempts through Clash, reads the recursive resolvers observed by the authoritative servers, classifies them (built-in public-DNS list plus [IPQuery](https://ipquery.io/sources)/[ipinfo](https://ipinfo.io) lookups) and compares them with the exit network and country. | Advisory. Warns when a local ISP resolver, a resolver in another country, a different ISP resolver or a public DNS provider with a foreign home region is observed. If the Wi-Fi or Ethernet adapter's DNS is your router, set it to a public resolver such as `1.1.1.1` and `8.8.8.8` and choose **Check again**. The probe is a sample; apps using their own DoH/DoT or a split tunnel rule can behave differently. |
| WebRTC / STUN | Compares a tunnel-bound UDP result from stun.l.google.com with the HTTPS exit | A different mapped address blocks launches. A missing reply is advisory. This does not test the browser itself. |
| IP reputation | Uses [IPQuery](https://ipquery.io/sources) over HTTPS to classify the current connection | A different address, non-US country or VPN, proxy, hosting, mobile or Tor flag blocks launches. Incomplete results are advisory. Classifications can be wrong. |
| Anthropic exits | Compares public trace replies from claude.ai, api.anthropic.com and console.anthropic.com | Any observed difference blocks launches, even if another site has no reply. Missing traces alone are advisory. |
| Exit stability | Counts distinct measured tunnel exits sampled during the last 48 hours | More than two is a warning. The first sample is informational while stability history accumulates. |
| Locale | Compares the Windows regional format with en-US | Advisory. |
| Time zone | Compares the Windows time zone with Pacific Time | Advisory. |
| Fingerprint | Reports local CJK font presence and Windows Do Not Track and Global Privacy Control settings | Informational when neutral; amber warning when CJK fonts or a privacy flag are present. Nonblocking. This is not a browser fingerprint test or an identity score. |

**Launch blocked** means a required check failed or a conflict was detected. **Ready with warnings** allows a launch after another check, but some advisory results were inconclusive or outside the expected range. An overall timeout or inability to verify the main connection blocks launches. There is no manual override.

### What leaves the device

IPinfo, ifconfig.co, IPQuery, cleanip.io, the Google STUN service and the three trace hosts can see the address that reaches them. For the DNS check, AI Hub opens a probe session at cleanip.io, resolves and requests random subdomains under a random per-run label at `dp.cleanip.io`, and reads back the resolver list for that session. Those random subdomains carry no account, app or device identifier. To classify observed resolver addresses, AI Hub sends those resolver IPs (not your approved list) to IPQuery, with an ipinfo lookup as fallback; well-known public DNS ranges are classified locally without a lookup. The operating system resolves hostnames and can reuse DNS cache entries. Trace requests do not use browser cookies or AI account credentials. The app does not send the approved list, local app list, fonts, Windows settings or exit history to those services. A tunnel check is a point-in-time observation. It cannot guarantee routing during later network changes.

Cleanip can also observe DNS client subnet (ECS) information supplied by a resolver. AI Hub may look up the reported subnet anchor and current exit IP using IPQuery or IPinfo. Resolver metadata can be reused in memory until you close AI Hub. The Windows probe uses a shorter time budget and independent network classification, so browser results may differ. A public resolver alone cannot establish which route the DNS request took.

### Exit history

The app records a measured tunnel address as a keyed digest, including when it is outside the approved list. Windows protects the digests, key and timestamps for the current user in `Native\stability.dat`. A changed exit is recorded immediately. Repeated observations of the same address are spaced at least five minutes apart. The next successful measurement removes samples older than 48 hours. To reset the history, close AI Hub and delete only that file. Earlier unencrypted history is not imported.

## Apps and local data

If you edit `apps.json` by hand, restart to reload it. Keep your own backup before updating. Supported targets include registered Store app IDs, ordinary local executable paths on fixed drives, HTTPS URLs, and terminal tiles with a command, executable path and optional local working folder. Terminal commands run in PowerShell only after a passing check and a tile click. Web links remain HTTPS-only; command scripts are imported only as terminal tiles. Only configure software, commands and links you trust. An unavailable tile shows the reason in its tooltip; use **Edit tile** to correct its target or executable path.

`Native\status.txt` contains the latest timestamp, result flags and count of available tiles. The app does not log plain IP addresses or command lines. Keep any older logs, archives, custom app lists and real addresses private.

## Differences from the earlier PowerShell edition

This version runs all fourteen diagnostic categories and rechecks the connection before launching a tile. A verified US country is mandatory. The local font and Windows privacy flag result is informational when neutral and an amber advisory when a signal is present. The reputation lookup uses HTTPS and the stability check records only tunnel samples. The interface provides a labeled exit editor, check counts, a window that reopens on a second click and a grid with saved order. The TUN check recognises both the `Meta` (`Meta Tunnel`) and `Mihomo` adapter names.

The old launch override, detailed command logs, downloaded website icons and legacy command-line self-test are omitted. The Add and Edit dialogs accept explicit kinds, notes, Store AppIDs, terminal commands/executables, working folders and dropped command scripts. Removing a tile deletes its entry after confirmation and keeps the previous list in the local backup; adding a previously disabled legacy entry revives it instead of duplicating it.

## Build from source

On x64 Windows with .NET Framework 4.8, inspect the files and open PowerShell in the `Native` folder. Close any running copy before building in place.

```powershell
.\Build.ps1
```

The build uses the Framework C# compiler and embeds the XAML and icon in `AI Hub.exe`. It requires no third-party packages. The executable is unsigned. Keep antivirus protection enabled. For the AI Hub 1.3.12 executable in this edition, the SHA-256 digest is `4C84DC1F1B4647E7F247F614A8A12CD53CB7E79AA08DB2711A9C7A71B2838355`. A local rebuild can produce a different digest.
