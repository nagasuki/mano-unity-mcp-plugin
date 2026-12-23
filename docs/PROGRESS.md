# Mano Unity MCP Plugin — Progress

Pinned upstream plugin baseline: v2.41.5,
`44f072f8f27042ce4f1d6642d8db7e5b11762247`.
Companion server baseline: v2.36.0,
`a669788cd367de7f0b7bfd657a66807a9156628a`.

## Status

| Phase | State | Plugin work |
|---|---|---|
| 0 — Baseline | PASS | License/NOTICE, route generator 338 baseline, Node + 26 native suites |
| 3 — Batch bridge | IN_PROGRESS | Managed worker opt-in + manifest/nonce auth + registry + guards implemented; 10 cold launches pass; GUI regression/null-device tests pending |
| 5+ | pending | authoring/advanced native validation |

- Working branch: `mano/development`
- `upstream` remote preserved; no public fork / origin created (see server
  `docs/DECISIONS.md` D-001).
- Pinned local tag: `upstream-plugin-v2.41.5`.
- The package is still at its upstream identity `com.anklebreaker.unity-mcp`
  during baseline capture. Migration to `com.manostudio.unity-mcp` is deliberately
  deferred until native validation/fixture evidence exists, to avoid breaking
  serialized references or test fixtures without proof.
- Route registry check passed: 338 routes.
- See companion server `docs/PROGRESS.md` and `docs/DECISIONS.md` for shared
  decisions and evidence.

Next plugin task: complete native baseline suite evidence, then implement the
Phase 3 managed batch worker while preserving GUI startup behavior.

## Phase 3 — Managed batch Unity bridge

State: **IN_PROGRESS** — core managed-worker gate passes; actual GUI regression
smoke and a real graphics-null-device run remain unexecuted.

### Changes
- Added `Editor/Mano/MCPManagedWorker.cs` (role manifest validation + request
  authorization) and directory meta. A worker starts only when ALL of these hold:
  - Unity is in batch mode and the launch argument `-manoWorkerManifest <path>`
    points inside the private user worker directory
    (`%LOCALAPPDATA%/ManoStudio/ManoUnityMCP/workers` on Windows).
  - The process is NOT an `AssetDatabase.IsAssetImportWorkerProcess()` and the
    command line has no `-quit`/`-executeMethod` (ordinary CI batch exclusion).
  - The manifest schema/role/generation/nonce, this PID, process start time
    (±5 s), canonical project path, installed Unity executable and version, and
    mode all match. `batch-gpu` refuses `-nographics` or a null graphics device;
    `batch-cpu` requires `-nographics`.
  - The launch window is unexpired on first claim; domain reloads in the same
    process resume only with the exact SessionState claim (nonce hash + PID +
    start ticks + generation).
- Both original `Application.isBatchMode` guards in `MCPBridgeServer.cs` are
  preserved. They now consult the verified worker role instead of being removed.
  Managed workers force-start regardless of interactive auto-start settings and
  do not mutate interactive `MCPSettingsManager.Port`.
- Every managed HTTP endpoint (ping, queue, context, routes) requires
  `X-Mano-Worker-Token` equal to the manifest nonce (constant-time compare);
  unauthenticated calls return 401. Loopback Host/Origin checks remain.
- Added additive read-only route `mano/worker-info` (authenticated in managed
  mode) returning role/generation/workerId/mode/project/PID/start time/Unity
  version/executable/protocolVersion/queueSessionId. Regenerated
  `MCPBridgeServer.Routes.g.cs` with `tools~/generate-routes.mjs`: **339 routes**.
  Added the route to `MCPCommandPolicy.ReadOnlyRoutes` and the HTTP read-only
  allowlist.
- Registry entries for managed workers append `managed`, `workerGeneration`,
  `workerMode`, `workerId`, `processStartTimeUtc`; interactive entries keep their
  original shape. Heartbeat/reload behavior is unchanged.
- Suppressed hidden GUI/network startup: `MCPNewsService` now returns in batch
  mode; existing Welcome `TryOpen` and toolbar code paths already skip batch.
- No package identity migration yet (`com.anklebreaker.unity-mcp` retained;
  migration + uninstall/rollback evidence is planned with authoring parity).

### Native evidence (10 cold launches, disposable fixture)
- `tools~/managed-worker-smoke.ps1` launched ten fresh managed `batch-gpu` Unity
  6000.6.0f1 workers against one disposable fixture; all ten passed:
  - manifest-verified registration with matching PID/generation/mode, port 7891
    reclaimed each time (no port exhaustion);
  - `/api/ping` unauthenticated = **401**, authenticated = **200**;
  - `/api/mano/worker-info` returns `role=managed-worker`, matching generation,
    mode, project, PID, Unity version and protocolVersion 3;
  - cross-origin request with valid token = **403**; unauthenticated queue submit
    = **401**;
  - native queue calls: `editor/state`, `scene/new`, `gameobject/create`
    (`ManoWorkerCube`), `gameobject/set-transform`, `scene/save`, `scene/new`,
    `scene/open`, `scene/hierarchy`; scene file persisted and reopened hierarchy
    contained the Cube;
  - generation 1..10 each cleanly started after the previous owned test worker
    was force-cleaned (disposable fixture only).
- Normal CI/batch exclusion: `Unity.exe -batchmode -nographics -quit` run neither
  started the bridge nor created a registry entry.
- Evidence: `Documentation~/validation/phase-3-managed-worker.json`.

### Tests/commands
- `node tools~/generate-routes.mjs --check` → up to date (339 routes).
- Compile validation in disposable fixture: Unity 6000.6.0f1, zero C# errors.
- Smoke: `pwsh tools~/managed-worker-smoke.ps1 -ColdLaunches 10` (report
  sanitized in phase-3 evidence).

### Issues / not executed
- **GUI regression**: not run; requires explicit user authorization to launch a
  Unity GUI. The GUI startup path was kept behind the unchanged interactive
  branch, but this is code inspection, not a GUI test.
- **Graphics null-device handling**: `batch-gpu` → `GraphicsDeviceType.Null`
  rejection is implemented; the host has an RTX 3060 so the real null-device
  path was not reproduced. A synthetic batch-gpu + `-nographics` rejection run is
  still pending.
- **AssetImportWorker process**: explicit guard is implemented and only one
  managed entry (the main PID) appeared during imports, but a dedicated test
  against an AssetImportWorker command line was not isolated yet.
- Package identity migration and `com.manostudio.unity-mcp` uninstall/rollback
  remain pending (Phase 5).
- No native verification of the Rust server's full route catalog yet.

### Plugins checkpoint
- Plugin: pending commit `feat(batch-bridge): enable safe managed Unity batch workers`.
- Server: unchanged, `d1a76ee78cb4883102a52eb67541fbedbc938cac`.

### Next task
Phase 4 — add safe worker shutdown/drain support where needed, then implement the
shared native supervisor daemon, worker lifecycle, memory metrics, compile/reload
recovery and CLI integration.
