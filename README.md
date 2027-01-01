# Claude Dedicated Environment

An independent Windows client for [Claude on the web](https://claude.ai/). Open a dedicated chat window with a fixed US English profile, a live Washington, DC clock and an optional proxy.

**[Download ClaudeEnvironment.exe for Windows x64](https://github.com/o1506193054-a11y/Claude-Dedicated-Environment/releases/latest/download/ClaudeEnvironment.exe)** · [Release notes and checksum](https://github.com/o1506193054-a11y/Claude-Dedicated-Environment/releases/latest)

![Workspace overview with the live Eastern clock and fixed regional profile](docs/workspace.png)

## Start a session

1. Download and run **ClaudeEnvironment.exe**. The executable is unsigned. You need 64-bit Windows 10 or 11, .NET Framework 4.8 and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
2. If your network requires a proxy, open **Proxy settings** before connecting.
3. Select **Open Claude**. A local page checks the browser profile before the client connects to Claude. Sign in on the service's own page. The toolbar shows the current host.
4. Select **Workspace** to return to the overview. **Resume Claude** returns to the open session.

The app does not change your Windows time zone, language, location or network settings. You need a Claude account and access to the service in a [supported region](https://www.anthropic.com/supported-countries). The app displays a notice if Anthropic reports that the service is unavailable.

## Regional profile

| Setting | Behavior inside the embedded workspace |
| --- | --- |
| Time zone | `America/New_York` follows Eastern Standard Time (UTC−05:00) and Eastern Daylight Time (UTC−04:00). The clock uses the runtime's time zone rules. |
| Language | The app interface, browser language list, default locale and HTTP language preference use `en-US`. |
| Geolocation | When claude.ai requests browser location, the workspace supplies a fixed city coordinate in Washington, DC (38.9072, −77.0369). This does not determine the public IP address or the service's region decision. |

Claude controls its own account language and generated responses. If needed, choose **Profile → Language → English** in Claude. Windows dialogs and external pages can follow their own language settings. See [Anthropic's language guide](https://support.claude.com/en/articles/10769299-how-to-use-claude-in-your-preferred-language).

## Proxy settings

![Proxy configuration with separate server, port, username and password fields](docs/proxy.png)

Turn on **Use a proxy**. Enter your server's hostname or IP address and a port from 1 to 65535. Enter a username and password only if your proxy requires them. A plain hostname uses HTTP. Prefix the server with `https://` for a TLS connection to the proxy. HTTP proxy authentication can expose credentials on the network. Use a trusted server.

- **Test connection** checks the draft settings in a separate private WebView2 session. It does not use your Claude cookies or save the draft.
- **Save changes** closes any open chat window and applies the connection profile. The client has no automatic direct fallback when a proxy fails. To return to direct mode, turn off the switch and save.
- The saved password is bound to the proxy host, protocol, port and username. When changing these, enter a new password or choose **Remove saved password** and save.
- The proxy applies to the embedded chat and the client's GitHub update check. Your system browser, Microsoft Store and Claude Desktop use their own connections.

## Claude Desktop and updates

**Claude Desktop** detects Anthropic's Windows package and offers to launch it or open the [official installer](https://claude.com/download) or Microsoft Store. This native app runs in its own window. It has its own settings, sign-in and [update mechanism](https://support.claude.com/en/articles/10065433-install-claude-desktop). This repository does not redistribute Anthropic's binaries.

The embedded web client receives web changes from Claude. For this Windows wrapper, choose **About & updates → Check for updates**. It checks this repository's latest release tag. To update, close the workspace and replace the executable with the new download. The client never silently installs release files.

## Local data

The app keeps its files in `%LOCALAPPDATA%\ClaudeEnvironment`. The saved connection profile is protected with Windows DPAPI for the current user. The password is not passed in process arguments or sent back to the settings page. Browser cookies and site data live in the separate Workspace profile. **Clear browsing data** signs you out of this workspace and clears its local browser data. It leaves your proxy settings and online conversation history intact.

The embedded site has no access to the local UI's host message channel. External links require confirmation before opening in your default browser. Some sign-in providers restrict embedded browsers. Check the host shown in the toolbar before signing in.

## Build and test

From the project directory, run these commands in PowerShell on Windows x64.

```powershell
.\Build.ps1
.\Build.ps1 -QA
Start-Process .\bin\ClaudeEnvironment-Test.exe -WindowStyle Hidden -Wait
Get-Content .\bin\checks.log
```

The build uses the .NET Framework C# compiler and local WebView2 libraries. The test executable writes isolated data under `bin\TestData` and captures its own UI in `bin`. It checks both DST transitions, the browser profile, credential storage, authentication with a loopback proxy, window transitions and clearing local test data. The fixture never forwards requests. Set `CE_LIVE=1` before running the test for a signed-out Claude availability check. Set `CE_RELEASE=1` to check the published GitHub release.

## Credits

This is an independent project with no affiliation with Anthropic. Claude and Claude Desktop are products of Anthropic. WebView2 SDK 1.0.3179.45 comes from the [Microsoft NuGet package](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45). See [license](WebView2-LICENSE.txt) and [notices](WebView2-NOTICE.txt). [Artwork details](docs/artwork.md).
