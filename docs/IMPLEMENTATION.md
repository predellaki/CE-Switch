# Implementation

## Routing

The current user's `microsoft-edge` and `MSEdgeHTM` open commands point to a private copy of Microsoft's `ie_to_edge_stub.exe`. An Image File Execution Options path filter matches only that private helper and invokes CE Switch's route entry point. The original `msedge.exe` is not intercepted.

`SearchRouting.TryGetWebSearchUrl` recognizes the observed Windows Search wrapper, including `source=WindowsSearchBox`, and known Windows Search URL markers. It rejects unrelated requests. Google mode extracts the inner query using form-query decoding and encodes it once in a Google search URL. Bing mode preserves the original, once-unwrapped URL.

Ordinary requests go back to Edge with its `--single-argument` convention. Chrome arguments use Windows command-line quoting. The application does not execute a shell command to open a search.

## State and restoration

The UI keeps the checkbox draft separate from the applied `UseGoogle` preference. Only Connect commits the selected engine. Restore does not accept a checkbox argument; it restores the owned Windows connection and then resets `UseGoogle=false`. Language is saved independently.

`ConnectionSettings` coordinates the existing installer and preference operations under the same reentrant named mutex. An engine-write failure after connection changes attempts both preference and connection rollback. Failed restoration remains retryable even when the preference write committed before verification failed. The checkbox is synchronized after confirmed success, not merely after a state refresh.

`Installation` records the original owned values in XML and verifies executable/helper hashes. Restoration preserves unrelated or foreign state rather than treating it as an owned value. The installed executable, helper, and XML records remain on disk after restore. Updates with a different installed binary require an explicit migration; this first public release does not include a general updater.

## Source map

| File | Responsibility |
|---|---|
| `src/Program.cs` | UI/worker/route entry points and process launching |
| `src/MainForm.cs` | WinForms layout, applied/draft state, language selector |
| `src/SearchRouting.cs` | Windows Search recognition and optional query conversion |
| `src/ConnectionSettings.cs` | Coordinated connection/engine apply and restore |
| `src/Installation.cs` | Owned registry changes, snapshots, hash checks, restoration |
| `src/AppPreferences.cs` | Engine/language persistence with readback verification |
| `src/AppText.cs` | Korean/English UI and diagnostic translation |
| `src/BrowserPaths.cs` | Browser executable discovery |

The public repository contains the application, approved icon, portable build entry point, and reusable tests. Local troubleshooting probes, system snapshots, conversations, and unrelated application investigations are not included.
