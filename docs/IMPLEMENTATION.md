# Implementation

## Routing

The current user's `microsoft-edge` and `MSEdgeHTM` open commands point to a private copy of Microsoft's `ie_to_edge_stub.exe`. An Image File Execution Options path filter matches only that private helper and invokes CE Switch's route entry point. The original `msedge.exe` is not intercepted.

`SearchRouting.TryGetWebSearchUrl` recognizes the observed Windows Search wrapper, including `source=WindowsSearchBox`, and known Windows Search URL markers. It rejects unrelated requests. Google mode extracts the inner query using form-query decoding and encodes it once in a Google search URL. Bing mode preserves the original, once-unwrapped URL.

Ordinary requests go back to Edge with its `--single-argument` convention. Chrome arguments use Windows command-line quoting. The application does not execute a shell command to open a search.

## State and restoration

The UI keeps both checkbox drafts separate from the applied engine and update-block state. Only Connect commits the choices. Restore does not accept checkbox arguments; it restores the owned Windows connection and original update configuration, then resets `UseGoogle=false`. Language is saved independently.

`ConnectionSettings` coordinates installation, preferences, and update policies under the same reentrant named mutex. Failed application rolls back attempted update changes, the engine preference, and the previous connection intent. Failed restoration remains retryable even when some restoration steps committed before verification failed. Checkbox drafts are synchronized after confirmed success, not merely after a state refresh.

`Installation` records the original owned values in XML and verifies executable/helper hashes. Restoration preserves unrelated or foreign state rather than treating it as an owned value. Active installation intent is separate from complete association health: a missing association enables Connect to repair it, while intact routes can still use Chrome. Repair preserves the original XML backup and refuses foreign association values.

The installed executable, helper, and XML records remain after restore. Before applying, v1.1.0 can migrate the exact published v1.0.5 binary. It validates ownership, SID, assets, and the original backup, retains the four original files in a protected sibling folder, and replaces the executable plus the hash fields in both XML records. Failed replacement rolls committed files back. The helper and original registry snapshot are preserved. Other predecessor binaries are rejected.

## Edge update block

`EdgeUpdateControl` uses Edge Stable's app-specific `Update{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}=0` policy. This policy disables both automatic and manual updater requests. It does not write `UpdateDefault`, WebView2's app policy, service start types, scheduled-task states, or Edge startup/background entries.

On a standalone PC, Edge Update needs its `IsEnrolledToDomain` management-test override to honor group policy. The implementation uses the 32-bit `SOFTWARE\Microsoft\EdgeUpdateDev` view, following [Microsoft's HOBL preparation harness](https://hobl.microsoft.com/docs/HOBL_Prep.html#disable-auto-updating-of-chrome-and-edge). This does not join Windows to a domain. If changing the effective managed state would change the shared updater's experimentation/configuration-service behavior, CE Switch preserves that behavior with its corresponding explicit policy.

Before mutation, a validated snapshot records exact prior registry values/types/absence and effective updater settings. Repeated application preserves that original snapshot. Fresh Edge Update policy-status COM instances verify Edge=disabled and unchanged WebView2 policy, check interval, and configuration-service behavior. Failure rolls changes back; incomplete recovery retains the snapshot for retry. Restore reinstates the previous values and removes only newly created empty keys.

Policy meanings: [Edge Update policies](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-update-policies#update), [experimentation/configuration control](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-update-policies#updaterexperimentationandconfigurationservicecontrol). Blocking covers the Edge updater; separate installers or Windows servicing can still replace Edge.

## Source map

| File | Responsibility |
|---|---|
| `src/Program.cs` | UI/worker/route entry points and process launching |
| `src/MainForm.cs` | WinForms layout, applied/draft state, language selector |
| `src/SearchRouting.cs` | Windows Search recognition and optional query conversion |
| `src/ConnectionSettings.cs` | Coordinated connection/engine apply and restore |
| `src/EdgeUpdateControl.cs` | Snapshotted update blocking, effective-policy verification, restoration |
| `src/Installation.cs` | Owned registry changes, snapshots, hash checks, restoration |
| `src/AppPreferences.cs` | Engine/language persistence with readback verification |
| `src/AppText.cs` | Korean/English UI and diagnostic translation |
| `src/BrowserPaths.cs` | Browser executable discovery |

The public repository contains the application, approved icon, portable build entry point, and reusable tests. Local troubleshooting probes, system snapshots, conversations, and unrelated application investigations are not included.
