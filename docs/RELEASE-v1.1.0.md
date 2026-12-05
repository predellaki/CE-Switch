# CE Switch v1.1.0

Repair Windows Search connections removed by an Edge update, and optionally block Edge updates through the same Connect button.

## Changes

- **Connect repairs missing associations.** An Edge installer can delete the per-user `MSEdgeHTM` registration. CE Switch now recognizes this as repairable, keeps the original restoration snapshot, and lets intact routes continue using the configured Chrome installation.
- **Block Edge automatic updates.** Checked means block; unchecked means restore the update configuration saved before blocking. The policy blocks both automatic and manual Edge Stable updater requests. WebView2's effective update policy and the shared updater's check interval/configuration-service behavior are preserved and verified.
- **Two draft checkboxes, two actions.** Google and update-block choices take effect only after Connect. Restore ignores both drafts and restores the original connection and update settings, turns Google redirection off, and keeps the language preference.
- **Upgrade from published v1.0.5.** Connect migrates the verified v1.0.5 installation, preserves the four original files in a protected backup folder, and rolls back partial file-replacement failures.
- Korean/English status and error messages, with the language selector at the bottom right.

Edge startup entries remain unchanged. No resident watcher, new startup task, process termination, or `msedge.exe` interception is added. Update blocking covers Edge Update; it does not block Windows servicing or separate installers.

## Validation

- Six isolated suites: **706 checks passed**.
- Independent reviewer: **9 additional repair checks passed**, separate production build passed, no unresolved findings.
- Live final executable repaired an intentionally removed owned association while preserving the original connection backup, update snapshot, Google setting, and language.
- Actual updater reported **Edge disabled**, with unchanged WebView2 policy, check interval, and configuration-service behavior. Native Korean/English UI and draft-only behavior were checked; the user confirmed visual apply/restore and enabled the switch again.
- A real reboot with this release has not been performed. See [validation details](https://github.com/predellaki/CE-Switch/blob/v1.1.0/docs/VALIDATION.md).

## Download and SmartScreen

File: **CE-Switch-v1.1.0-x64.exe**, Windows x64, **768,000 bytes**.

This executable is **unsigned**. If Microsoft Defender SmartScreen displays “Windows protected your PC”, verify the release source and SHA-256, then select **More info → Run anyway**. On Korean Windows: **추가 정보 → 실행**. Managed policies can remove that option.

```text
B69DC03EA3F3B7773FC41824E5873DEC4AEF9A9127A0C4DEAE073094991FD771
```

```powershell
Get-FileHash -LiteralPath .\CE-Switch-v1.1.0-x64.exe -Algorithm SHA256
```

The release includes `SHA256SUMS`. The Microsoft helper embedded inside CE Switch remains unmodified and Microsoft-signed; that signature does not sign CE Switch itself.
