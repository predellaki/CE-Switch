# CE Switch

Open Windows taskbar web search results in **Chrome**, optionally switch **Bing to Google**, block **Edge updates**, and restore the previous settings with one button.

CE Switch is a small Windows desktop utility with a Korean/English interface. Settings remain active after you close the window; no tray app, background watcher, startup task, or process termination is required.

## Download

**[Download CE Switch v1.1.0 for Windows x64](https://github.com/predellaki/CE-Switch/releases/download/v1.1.0/CE-Switch-v1.1.0-x64.exe)**

Find the executable, checksum file, and release notes on the [Releases page](https://github.com/predellaki/CE-Switch/releases). Windows 11 x64, .NET Framework 4.8, Chrome, and Edge are required. Applying or restoring the connection requests administrator approval. This version targets a single Windows user; use administrator approval for that same account.

The executable's window title is **Windows Search Browser** in English and **Windows 검색 브라우저** in Korean.

### SmartScreen

This release is **not digitally signed**. If Microsoft Defender SmartScreen shows **“Windows protected your PC”**, verify the download and SHA-256 below, then click **More info → Run anyway**. On Korean Windows, click **추가 정보 → 실행**.

Microsoft explains how unsigned/new downloads can trigger this prompt in its [SmartScreen reputation documentation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation). Managed Windows policies may omit the Run anyway option.

### SHA-256

File: `CE-Switch-v1.1.0-x64.exe` — **768,000 bytes**

```text
B69DC03EA3F3B7773FC41824E5873DEC4AEF9A9127A0C4DEAE073094991FD771
```

Verify the downloaded file in PowerShell:

```powershell
Get-FileHash -LiteralPath .\CE-Switch-v1.1.0-x64.exe -Algorithm SHA256
```

The same digest is provided in [SHA256SUMS](SHA256SUMS) and as a release attachment.

## Use

1. Run the executable.
2. Select **Switch Bing searches to Google** if you want Google results.
3. Select **Block Edge automatic updates** if you want to prevent the Edge updater from replacing the search connection.
4. Click **Connect to Chrome** to apply both choices and repair an interrupted connection.
5. Use **Restore previous settings** to undo the connection, Google redirection, and CE Switch's update block.

| Action | Result |
|---|---|
| Change either checkbox only | Selects an option; nothing is applied or saved yet. |
| Google checked, then Connect | Opens taskbar web searches in Chrome with Google results. |
| Google unchecked, then Connect | Opens taskbar web searches in Chrome with the original Bing URL. |
| Update block checked, then Connect | Blocks Edge Stable's automatic and manual updater requests. |
| Update block unchecked, then Connect | Restores the update settings saved before blocking; Chrome remains connected. |
| Click Restore previous settings | Restores the original Windows connection and pre-block update settings, and turns Google redirection off, regardless of either checkbox. |

The gray status box shows the **applied** state. A separate message identifies unapplied selections. Changing the language or moving focus keeps those selections; closing the window discards unapplied changes. A successful restore clears both checkboxes. If an operation fails, the UI reports it and allows restoration to be retried.

Use the **한국어 / English** dropdown at the bottom right to change the interface language immediately. The language is remembered separately and survives restoration. Closing the window does not undo applied settings.

## Scope

- Handles web searches launched through recognized Windows Search links. Google mode preserves the search query, including Unicode and punctuation; Bing mode preserves the original search URL.
- Leaves the taskbar search panel, its preview results, and its “Web search · Edge” label unchanged. The selected browser and engine are used when the web result is opened.
- Forwards ordinary Edge links and file requests to Edge. It does not replace the system's default browser for other applications.
- Does not install a service or watch/kill processes. It does not register an interception rule for `msedge.exe`.
- Update blocking targets Edge Stable's updater requests. WebView2's effective update policy and the shared updater's check interval/configuration-service behavior are checked for preservation. Edge startup/background entries remain unchanged.

Edge's update installer can delete a per-user search association. When that happens, Connect repairs the missing owned association while preserving the original restoration snapshot. Unrelated associations are not overwritten. An automatic upgrade from the exact published v1.0.5 executable is included; original installation files are retained in a protected sibling backup folder. This is not a general-purpose application updater.

Blocking also blocks manually requested Edge updates through Edge Update. The checkbox does not block Windows Update, another browser channel, or a separate installer replacing Edge. Uncheck it and click Connect, or click Restore, to return to the previous update configuration.

Applying settings stores the executable, a Microsoft-signed helper, and restoration records in `%ProgramFiles%\TaskbarWebSearch`. Preferences are stored under `HKCU\Software\TaskbarWebSearch\Preferences`; the original update-policy snapshot is stored under `HKCU\Software\TaskbarWebSearch\UpdateBlock`. Restore undoes the owned connection and update changes and resets `UseGoogle` to false, while retaining the language and restoration records. Keep those records until restoration is complete.

## Build and test

The application uses C# and .NET Framework WinForms. No NuGet packages or .NET SDK download is needed.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
```

The build checks the compiler, approved icon, and Microsoft helper against the pinned hashes in [build-inputs.json](build-inputs.json). It locates the matching helper in installed Edge version folders. The v1.0.5 baseline uses the helper from **Edge 158.0.4370.45**. If that exact helper is stored elsewhere, pass `-StubPath`; `-CompilerPath` can likewise select a matching compiler. A missing or different pinned input stops the build instead of silently changing the release inputs.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -StubPath 'D:\build-inputs\ie_to_edge_stub.exe'
```

Local output goes to `artifacts\CE-Switch.exe`, with a build fingerprint alongside it. A local rebuild can have a different hash from the published executable; the download hash above identifies the exact release asset.

The default test runner covers routing, preferences, installation snapshots/migration/repair, coordinated apply/restore failures, update policy transactions, and UI drafts/layout. It uses isolated test data and fake update backends; it does not change the live browser connection or update policies. Test output is ignored by Git. See [validation](docs/VALIDATION.md) for the checks and their limits, and [implementation](docs/IMPLEMENTATION.md) for the routing and restoration design.

## Credits

The protocol/helper routing approach follows [AveYo's OpenWebSearch](https://github.com/AveYo/fox/blob/main/ChrEdgeFkOff.cmd). CE Switch uses a path filter for its own private copy of `ie_to_edge_stub.exe`; it does not intercept the Edge executable itself.

The helper is an unmodified Microsoft-signed Edge component embedded in the release executable. That signature belongs to the helper; it does not sign CE Switch. Chrome and Edge names and marks belong to their respective owners. CE Switch is an independent project.
