# CE Switch v1.0.5

First public release of CE Switch for Windows x64.

- Open Windows taskbar web searches in Chrome.
- Optionally convert Bing searches to Google when clicking Connect to Chrome.
- Restore the original connection and disable Google redirection with one button, regardless of checkbox state.
- Switch between Korean and English at the bottom right.
- Use the approved Chrome/Edge hybrid icon.
- Keep unapplied choices separate from current settings and preserve a retry after a failed restore.

## Download and launch

Download `CE-Switch-v1.0.5-x64.exe` from this release. It is an unsigned executable. If SmartScreen shows **“Windows protected your PC”**, compare the SHA-256 below and click **More info → Run anyway** (**추가 정보 → 실행** on Korean Windows).

The application requests administrator approval when applying or restoring the connection. Use approval for the same Windows account. Closing its window leaves applied settings in place.

## SHA-256

File: `CE-Switch-v1.0.5-x64.exe`

Size: `733184` bytes

```text
14058C7AD58FE013B1DC1DEA892B48EC5322566E9DE0B420298F1B922092335B
```

```powershell
Get-FileHash -LiteralPath .\CE-Switch-v1.0.5-x64.exe -Algorithm SHA256
```

`SHA256SUMS` is also attached. The release executable is the verified v1.0.5 build with a public download filename; its bytes have not been changed.

## Validation

The v1.0.5 connection/engine coordinator, UI state handling, and independent failure-boundary checks passed. Live Connect and Restore operations were tested with both checkbox states, and both restorations matched the original owned registry snapshot. The taskbar/browser dispatch path was verified during development; the actual taskbar click was not repeated for the v1.0.5 UI change. Other PCs and Windows builds are not claimed to have been tested.

See the repository's [validation record](https://github.com/predellaki/CE-Switch/blob/main/docs/VALIDATION.md) for the public-source checks and scope.
