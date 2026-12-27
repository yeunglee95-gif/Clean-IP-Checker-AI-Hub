# AI Hub for Windows

AI Hub is a portable Windows IP checker and launcher. Bring your own US VPS or trusted US exit and configure it in Clash Verge. AI Hub checks the tunnel, route, public IPv4 address and country before opening apps, terminals or websites. **No VPS access, proxy profile, subscription or approved IP address is included.**

## Download and install (for team members)

**[Download the latest published Windows x64 ZIP](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/releases/latest)**

Version 1.3.12 starts with an empty approved list. You can also [download the repository ZIP](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/archive/refs/heads/main.zip), extract it and open `ai-hub\Native\AI Hub.exe`. Older releases may contain a documentation placeholder; remove it before adding your address.

1. Download the ZIP and extract the entire versioned folder to a normal location, for example `Documents\AI Hub`. Do not run it from inside the ZIP.
2. Open the extracted folder and double-click **`Start AI Hub.cmd`** (or open `Native\AI Hub.exe`). No installer or administrator approval is needed.
3. In AI Hub, choose **Exits**. Enter the **public IPv4 address of your own US exit** as confirmed by your provider. Choose a label such as `My VPS`, then choose **Save and check**. Add one entry per approved address. Never enter connection credentials in AI Hub.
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

AI Hub shows four connection results at the top and ten selectable diagnostics below. The banner turns red when launch is blocked and green when the required checks pass. Each diagnostic has its own color, icon and label. Select a card to see what AI Hub measured or why it skipped the test. Choose **Check again** to clear the previous results and run a fresh check. Each run gets a number and a completion time.

- **Connection** covers the TUN adapter, network route, public IPv4, country, core process and IPv6.
- **Network diagnostics** cover DNS, WebRTC / STUN, IP reputation, Anthropic exits and 48-hour exit stability. The DNS card uses Cleanip.io to observe which recursive resolvers handle random names. A network or country mismatch is an advisory warning. Check the adapter DNS and tunnel routes, then repeat the test in your browser. Public DNS alone cannot prove that queries traveled through the tunnel.
- **Local information** covers Windows locale, time zone and a limited fingerprint check.

TUN, routing, the core process, the approved IP and a US location are required. Observed address conflicts or blocked reputation classifications prevent launch. A diagnostic without a measurement or with a DNS leak warning can produce **Ready with warnings**. Read the [launch rules, privacy details and limitations](ai-hub/README.md) before relying on a result. AI Hub has no launch override and does not monitor an app after it opens.

## Source and development

To package a public ZIP, run `python package-public.py` from a reviewed commit. It reads only listed files from Git, creates an empty approved list and uses the public app examples. Never distribute an installed folder. Keep private deployment kits and backups outside the repository.

Requires x64 Windows 10 or 11, .NET Framework 4.8 and a Clash Verge TUN adapter named `Meta` or `Mihomo`. The included executable is unsigned. The source and [build instructions](ai-hub/README.md#build-from-source) are included. PowerShell is only used for the optional build.

## License

[MIT](LICENSE) for the code. Brand artwork is excluded as described in [NOTICE](ai-hub/NOTICE).
