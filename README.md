# AI Hub for Windows

AI Hub is a portable Windows launcher for apps, terminals and websites. It checks Clash Verge TUN, the network route, your approved public IPv4 address and a US location before opening a tile. It runs as a native WPF desktop app with its own taskbar icon.

## Download and install (for team members)

**[Download AI Hub 1.3.11 for Windows x64 (ZIP)](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/releases/latest/download/AI-Hub-1.3.11-win64.zip)**

1. Download the ZIP and extract the whole `AI-Hub-1.3.11` folder to a normal location, for example `Documents\AI Hub`. Do not run it from inside the ZIP.
2. Open the extracted folder and double-click **`Start AI Hub.cmd`** (or open `AI-Hub-1.3.11\Native\AI Hub.exe`). No installer or administrator approval is needed.
3. In AI Hub, choose **Exits**. Replace the placeholder `203.0.113.10` with the **public IPv4 address of your own VPS/US exit** (the address websites see when you are connected through your server). Choose a label such as `My VPS`, then choose **Save and check**. Add one entry per approved exit address if your server has several.
4. In Clash Verge, connect to **your own** server and turn on **TUN mode**. Clash Verge should create a TUN adapter named `Meta` or `Mihomo`. AI Hub does not configure Clash Verge or your VPS, and the download contains no proxy credentials or subscriptions.
5. Back in AI Hub, choose **Check again**. A green banner means launching is permitted; a red banner means launching is blocked. Select any card to read the reason and fix it.
6. To keep AI Hub on the taskbar, right-click the running AI Hub icon in the taskbar and choose **Pin to taskbar**. Keep the extracted folder in place; AI Hub is portable.

**Requirements:** x64 Windows 10 or 11, .NET Framework 4.8 (normally included with Windows), and Clash Verge with TUN mode enabled. The included executable is unsigned. Verify its SHA-256 with the value in the release notes if needed.

**Privacy:** `exits.json`, `apps.json`, `Native\stability.dat` and your Clash/VPS credentials are private. Never share them. Each team member uses their own VPS exit address in **Exits**. The DNS check uses random probe names at cleanip.io and sends observed resolver IP addresses to IPQuery (ipinfo as fallback) for network classification; see [what leaves the device](ai-hub/README.md#what-leaves-the-device).

**Updating:** Back up your `apps.json` and `exits.json`, extract the new release into a fresh folder, copy those two files into it, and keep the new `Native` folder together with them.

## Add apps, browsers and web consoles

Drag a Chrome shortcut, installed app, or HTTPS link onto the window. Review its destination, name and group, then choose **Add tile**. You can also use **+ Add** to browse or paste an address. Drag tiles to change the saved order, including across pages. Click the tile menu for positioning options or **x** to remove a tile. Organizing tiles works even while launches are blocked.

## Daily workflow

1. Open Clash Verge, connect to your approved server and enable TUN mode.
2. Open AI Hub and wait for the check to finish. Launching requires a green banner (a green banner with an amber warning triangle still allows launch).
3. Click a tile. AI Hub checks the connection again immediately before every launch.
4. If launching is blocked, read the red banner and select the diagnostic card for the specific reason. There is no launch override.

## Window and navigation

The launcher has a fixed 986 x 632 window with rounded corners. It shows up to ten app tiles in two rows of five, with all connection checks visible. Additional tiles appear on separate pages. Use the category chips to filter the grid by group, drag a tile over the page arrows to move it to another page, or use **Page Up** and **Page Down** to change pages. Choose **Exits** to edit approved IPv4 addresses. Press **Esc** to close the main window. Launching the same installation a second time restores the existing window.

## Fourteen checks

AI Hub 1.3.11 shows four connection results at the top and ten selectable diagnostics below. The banner turns red when launch is blocked and green when the required checks pass. Each diagnostic has its own color, icon and label. Select a card to see what AI Hub measured or why it skipped the test. Choose **Check again** to clear the previous results and run a fresh check. Each run gets a number and a completion time.

- **Connection** covers the TUN adapter, network route, public IPv4, country, core process and IPv6.
- **Network diagnostics** cover DNS, WebRTC / STUN, IP reputation, Anthropic exits and 48-hour exit stability. The DNS card follows the same probe method as the Cleanip.io DNS section: it checks which recursive resolvers answer random probe names and warns when a local ISP resolver, a foreign resolver or a public resolver with a different home region bypasses the exit. It is advisory and never blocks launch. If it reports a Wi-Fi or Ethernet ISP resolver, set that adapter's DNS to a public resolver such as `1.1.1.1` and `8.8.8.8` (or keep DNS inside the tunnel), then choose **Check again**.
- **Local information** covers Windows locale, time zone and a limited fingerprint check.

TUN, routing, the core process, the approved IP and a US location are required. Observed address conflicts or blocked reputation classifications prevent launch. A diagnostic without a measurement or with a DNS leak warning can produce **Ready with warnings**. Read the [launch rules, privacy details and limitations](ai-hub/README.md) before relying on a result. AI Hub has no launch override and does not monitor an app after it opens.

## Source and development

The release ZIP contains the application and runtime files. Source code, build instructions and the full technical documentation are in this repository; the [repository ZIP](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/archive/refs/heads/main.zip) is for developers, not the normal team install.

Requires x64 Windows 10 or 11, .NET Framework 4.8 and a Clash Verge TUN adapter named `Meta` or `Mihomo`. The included executable is unsigned. The source and [build instructions](ai-hub/README.md#build-from-source) are included. PowerShell is only used for the optional build.

## License

[MIT](LICENSE) for the code. Brand artwork is excluded as described in [NOTICE](ai-hub/NOTICE).
