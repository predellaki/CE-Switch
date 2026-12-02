# Validation — v1.0.5

Public-source packaging was checked on **December 3, 2026 (Asia/Seoul)**. The eight runtime source files match the verified v1.0.5 source fingerprints in `build-inputs.json`. Packaging changes add English documentation, a portable build/test entry point, and neutral search fixtures; they do not change the runtime behavior.

## Public-source checks

An independent reviewer ran these commands from the public source directory:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
```

| Check | Result |
|---|---|
| Build with pinned compiler, helper, and icon | PASS |
| Routing: search recognition, query conversion, quoting, rejected requests | 176 PASS |
| Preferences: isolated persistence, strict types, translation, language preservation | 109 PASS |
| Installation: snapshots, owned values, conflicts, file/hash boundaries | 48 PASS |
| Connection/engine coordination: rollback, repeated restore, write failures, mutex | 70 PASS |
| Total for the four isolated suites | **403 PASS** |
| Runtime source fingerprints | All 8 match the release baseline |
| Published executable candidate | 733,184 bytes; SHA-256 matches below |
| Public scope and privacy inspection | No detected personal machine paths, account data, credentials, or unrelated diagnostic artifacts |

The test runner writes local evidence under ignored `artifacts/`. Its installation tests use isolated test data; they do not apply or restore the live browser connection. Generated snapshots can contain local machine identifiers and must remain excluded from source control.

## Previously completed runtime validation

Before packaging this release, v1.0.5 was checked with:

- 73 WinForms draft/applied-state, language, layout, and failure-state checks at 175% desktop scaling.
- 21 independent UI/worker failure-boundary checks, including checkbox ON/OFF and engine reset committed/not committed. Restore stays retryable until confirmed success.
- Live checkbox changes that left applied settings unchanged until Connect.
- Live Connect with Google, plus Restore with both checked and unchecked states. Each restoration matched the original owned registry snapshot and reset Google redirection.
- Actual Korean/English UI switching and preservation of the approved seven icon frames.

Actual taskbar-to-Chrome dispatch and ordinary Edge forwarding were verified earlier during development. The actual taskbar click was not repeated for the v1.0.5 UI change or this publication step. Other Windows builds/PCs, other display scales, actual UAC cancellation, and post-reboot behavior are not claimed to have been tested.

## Exact release asset

The public download is the verified v1.0.5 executable with a public-facing filename; its bytes are unchanged. A new local compilation has its own output hash and is not substituted for this verified asset.

```text
File:   CE-Switch-v1.0.5-x64.exe
Bytes:  733184
SHA256: 14058C7AD58FE013B1DC1DEA892B48EC5322566E9DE0B420298F1B922092335B
```

The unsigned release is documented with the SmartScreen **More info → Run anyway** instructions and a separately downloadable checksum file. The source and release notes make no code-signing claim for CE Switch.
