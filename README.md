# AI Hub for Windows

AI Hub is a portable Windows launcher for apps, terminals and websites. It checks Clash Verge TUN, the network route, your approved public IPv4 address and a US location before opening a tile. It runs as a native WPF desktop app with its own taskbar icon.

## Add apps, browsers and web consoles

Drag a Chrome shortcut, installed app, or HTTPS link onto the window. Review its destination, name and group, then choose **Add tile**. You can also use **+ Add** to browse or paste an address. Right-click a tile to remove it. Organizing tiles works even while launches are blocked.

## Get started

1. [Download the repository ZIP](https://github.com/yeunglee95-gif/Clean-IP-Checker-AI-Hub/archive/refs/heads/main.zip) and extract it. Keep the entire `ai-hub` folder together.
2. Inside `ai-hub`, copy `apps.example.json` to `apps.json` and `exits.example.json` to `exits.json` if you don't already have these files. Replace the documentation address with the public IPv4 address you trust for your US exit. Keep this file private.
3. Open `ai-hub\Native\AI Hub.exe`. To pin it, right-click the running AI Hub icon in the taskbar and choose **Pin to taskbar**.
4. Enable TUN mode in Clash Verge and select **Check again**. Choose an available tile once the checks pass. AI Hub checks again immediately before each launch.

Requires x64 Windows 10 or 11, .NET Framework 4.8 and a Clash Verge TUN adapter named `Mihomo`. The included executable is unsigned. The source and [build instructions](ai-hub/README.md#build-from-source) are included. PowerShell is only used for the optional build.

**Upgrading from the PowerShell version?** Back up your local `exits.json` and `apps.json` outside the checkout before updating. Both files are now private and ignored by Git. Restore your own settings after extracting or pulling. Replace any old shortcut to PowerShell or `AIHub.exe` with one pointing to `Native\AI Hub.exe`.

## What changed

The earlier PowerShell version reported 14 checks. This edition shows four required results. The US country check is now mandatory. Network routing includes a conditional IPv6 check. If TUN is inactive, AI Hub stops before looking up the public IP. Unavailable results keep launches blocked.

This version omits the old override. Manage approved exits in the local JSON file. It does not monitor traffic after launching an app. See the [check comparison, configuration and limitations](ai-hub/README.md).

## License

[MIT](LICENSE) for the code. Brand artwork is excluded as described in [NOTICE](ai-hub/NOTICE).
