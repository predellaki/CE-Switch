# Validation — v1.1.0

Validated on **December 5, 2026 (Asia/Seoul)** with Windows 11 build 26300, Edge **158.0.4370.61**, Edge Update **1.3.323.19**, and 175% desktop scaling.

## Automated and independent checks

An independent reviewer ran the six isolated suites, inspected the integrated changes, compiled a separate production executable with the pinned inputs, and added an independent repair harness. Two review findings were fixed and their affected checks rerun; unchanged suite results were retained.

| Check | Result |
|---|---|
| Routing and native argument round trips | 176 PASS |
| Preferences, language, nested diagnostics | 125 PASS |
| Installation snapshots, deletion repair, migration and rollback | 117 PASS |
| Coordinated connection/Google/update apply and restore | 107 PASS |
| Update snapshots, exact value types/absence, effective-policy checks, rollback | 139 PASS |
| UI drafts, busy/cancel/failure, language and layout | 42 PASS |
| Six-suite total | **706 PASS** |
| Additional reviewer-authored repair harness | **9 PASS** |
| Independent production build and final source review | PASS; no unresolved findings |

The repaired cases include a deleted association that originally existed, rollback to the operation-start absence, preservation of the original backup and foreign values, and English migration errors that preserve Korean file paths verbatim. Migration tests include an actual file lock causing the third replacement to fail and both earlier replacements to roll back.

## Live evidence and boundaries

- The Edge installer log recorded deletion of the per-user `MSEdgeHTM` registration during an Edge update. Its installer process and deletion time were distinct from the later Edge startup/finalization activity. The Edge startup entry was preserved.
- A controlled update-policy probe reported **Edge 1 → 0 → 1**, while WebView2 remained **1** and the shared check interval remained **595 minutes**. Original policy values and absence were restored after that probe.
- The actual application subsequently applied its block: fresh updater COM readback reported **Edge 0**, **WebView2 1**, **595 minutes**, and unchanged configuration-service permission (**true**). The tool's snapshot and policy ownership also verified.
- Native Korean/English UI and draft-only behavior were checked. Toggling the update checkbox alone left the effective policy and installed files unchanged. Language switching preserved the draft. The user confirmed visual apply/restore and then enabled the switch again.
- The installed published v1.0.5 executable migrated successfully through the application. The final local candidate was deployed through the same validated file transaction, preserving original XML settings, preferences, and update snapshots.
- The **final release executable** repaired an intentionally deleted owned association through its actual elevated `--apply` worker. The degraded state kept its configured Chrome and enabled repair; the final state verified active. The original installation backup, original update snapshot, Google preference, and language were unchanged.
- Final state: **Chrome + Google + Edge update block, Korean**. The Edge startup entry still matched its original value. The installed executable matches the release SHA-256 below.

The user-assisted restoration report is distinct from the machine-read policy checks. A real reboot after this final release, other PCs/Windows builds, and actual UAC cancellation have not been tested. The UI cancellation test injects the cancelled result; the extra layout scale test is a synthetic control resize. Offscreen rendering omitted some Latin text in Korean strings; native rendering showed those strings intact.

## Exact v1.1.0 asset

```text
File:   CE-Switch-v1.1.0-x64.exe
Bytes:  768000
SHA256: B69DC03EA3F3B7773FC41824E5873DEC4AEF9A9127A0C4DEAE073094991FD771
```

The compiler, Microsoft helper, and approved icon retain their pinned fingerprints. Source fingerprints and the exact release identity are recorded in `build-inputs.json`. Private diagnostics, snapshots, reviewer artifacts, and local candidate backups remain excluded from Git.

---

# Historical validation — v1.0.5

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
