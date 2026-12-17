# AI Hub for Windows

AI Hub is a portable Windows launcher for apps, terminals and websites. It checks Clash Verge TUN, the network route, your approved public IPv4 address and a US location before opening a tile. It runs as a native WPF desktop app with its own taskbar icon.

## Add apps, browsers and web consoles

Drag a Chrome shortcut, installed app, or HTTPS link onto the window. Review its destination, name and group, then choose **Add tile**. You can also use **+ Add** to browse or paste an address. Drag tiles to change the saved order, including across pages. Click **≡** for positioning options or **×** to remove a tile. Organizing tiles works even while launches are blocked.

## Get started

1. [Download the repository ZIP](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/archive/refs/heads/main.zip) and extract it. Keep the entire `ai-hub` folder together.
2. Inside `ai-hub`, copy `apps.example.json` to `apps.json` and `exits.example.json` to `exits.json` if you don't already have these files. Replace the documentation address with the public IPv4 address you trust for your US exit. Keep this file private.
3. Open `ai-hub\Native\AI Hub.exe`. To pin it, right-click the running AI Hub icon in the taskbar and choose **Pin to taskbar**.
4. Enable TUN mode in Clash Verge and select **Check again**. Choose an available tile once the checks pass. AI Hub checks again immediately before each launch.

Requires x64 Windows 10 or 11, .NET Framework 4.8 and a Clash Verge TUN adapter named `Meta` or `Mihomo`. The included executable is unsigned. The source and [build instructions](ai-hub/README.md#build-from-source) are included. PowerShell is only used for the optional build.

**Upgrading from the PowerShell version?** Back up your local `exits.json` and `apps.json` outside the checkout before updating. Both files are now private and ignored by Git. Restore your own settings after extracting or pulling. Replace any old shortcut to PowerShell or `AIHub.exe` with one pointing to `Native\AI Hub.exe`.

## Window and navigation

The launcher has a fixed 986 × 632 window with rounded corners. It shows up to ten app tiles in two rows of five, with all connection checks visible. Additional tiles appear on separate pages. Use the category chips to filter the grid by group, drag a tile over the page arrows to move it to another page, or use **Page Up** and **Page Down** to change pages. Choose **Exits** to edit approved IPv4 addresses. Press **Esc** to close the main window. Launching the same installation a second time restores the existing window.

## Fourteen checks

AI Hub 1.3.10 shows four connection results at the top and ten selectable diagnostics below. The banner turns red when launch is blocked and green when the required checks pass. Each diagnostic has its own color, icon and label. Select a card to see what AI Hub measured or why it skipped the test. Choose **Check again** to clear the previous results and run a fresh check. Each run gets a number and a completion time.

- **Connection** covers the TUN adapter, network route, public IPv4, country, core process and IPv6.
- **Network diagnostics** cover DNS, WebRTC / STUN, IP reputation, Anthropic exits and 48-hour exit stability.
- **Local information** covers Windows locale, time zone and a limited fingerprint check.

TUN, routing, the core process, the approved IP and a US location are required. Observed address conflicts or blocked reputation classifications prevent launch. A diagnostic without a measurement can produce **Ready with warnings**. Read the [launch rules, privacy details and limitations](ai-hub/README.md) before relying on a result. AI Hub has no launch override and does not monitor an app after it opens.

## License

[MIT](LICENSE) for the code. Brand artwork is excluded as described in [NOTICE](ai-hub/NOTICE).
