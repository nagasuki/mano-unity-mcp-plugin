# Plugin Decisions

This repository records plugin-specific decisions. Shared decisions (baselines,
licensing, fork policy, worker invariants) live in the companion server
repository's `docs/DECISIONS.md` and are referenced rather than duplicated.

## P-001 — Baseline identity retained until migration evidence exists
- Status: accepted (2026-12-23)
- Keep `com.anklebreaker.unity-mcp` and all serialized `.meta` GUIDs unchanged
  while collecting pinned v2.41.5 baseline evidence.
- Target identity is `com.manostudio.unity-mcp` with attribution to
  AnkleBreaker MCP. Migration must preserve serialized references, not regenerate
  GUIDs mechanically, and must include uninstall/rollback checks.
- Validation scripts currently reference the upstream package identity; update
  them only together with a tested migration.

## P-002 — Batch bridge safety is an opt-in worker contract
- Status: implemented in Phase 3 (batch-worker smoke passes; GUI regression and
  graphics-null-device test pending)
- Keep both pinned `Application.isBatchMode` early returns by default.
- A managed worker is admitted only via a private launch manifest/nonce and
  native identity checks; AssetImportWorker and ordinary CI batch jobs are
  rejected. GUI/news/welcome paths remain suppressed for managed workers.
- Do not hand-edit `MCPBridgeServer.Routes.g.cs`; regenerate via
  `node tools~/generate-routes.mjs`.

## P-004 — Managed worker launch manifest (v1)
- Status: accepted and implemented
- Path: `%LOCALAPPDATA%/ManoStudio/ManoUnityMCP/workers/worker-*.json`, supplied
  through the explicit command-line argument `-manoWorkerManifest`. Locally
  scoped path under the user profile; the supervisor is responsible for keeping
  the directory private.
- Required fields: `schemaVersion=1`, `role="managed-worker"`, `generation`,
  `pid`, `processStartTimeUtc`, canonical `projectPath`, `unityVersion`,
  canonical `unityExecutable`, `mode` (`batch-gpu` or `batch-cpu`), optional
  `preferredPort`, 32–128 hex char `nonce`, `createdAtUtc`, `expiresAtUtc`.
- Validation: process must be batch mode, non-AssetImportWorker, no
  `-quit`/`-executeMethod`; PID/start time (±5 s)/project/executable/version/mode
  must match. First claim must fall inside the launch window. Domain reloads use
  a SessionState claim hash (nonce hash + manifest path + PID + start ticks +
  generation) so another process cannot inherit it. The raw nonce is never
  logged.
- HTTP auth: every managed endpoint requires `X-Mano-Worker-Token` equal to the
  nonce; interactive GUI bridges keep legacy compatibility.
- Security boundary: plugin checks manifest path containment and field
  consistency; it does not inspect Windows ACLs itself. The supervisor owns
  directory/file ACLs and must not pass nonces as command-line arguments.

## P-005 — Additive Mano routes
- `mano/worker-info` is read-only, present in the generated registry and
  authenticated in managed mode.
- `mano/worker-exit` is a write route (POST-only, authenticated) used by the
  supervisor for safe native exit. It is never available on non-managed workers.
- Route registry count after Phase 4: **340**. Baseline parity remains 338; the
  additive Mano routes are tracked separately from the pinned upstream manifests.

## P-006 — Safe worker exit is explicit and lossless by default
- `mano/worker-exit` (Phase 4) refuses compilation/update/play transitions,
  always refuses unnamed dirty scenes, and refuses named dirty scenes unless the
  supervisor explicitly passes save or discard flags. It never calls
  `EditorApplication.Exit` until those checks pass, and it relies on a 0.5 s
  delay so queue responses flush before process exit.
- Test-runner job leases are not inspected inside the plugin exit handler yet;
  the supervisor owns those leases. This is a documented limitation.

## P-007 — UPM identity migration preserves assembly names and metas
- Status: implemented in Phase 5; install/uninstall/reinstall tested on Unity
  6000.6.0f1.
- Package identity moves to `com.manostudio.unity-mcp` (version 2.42.0).
- Existing assembly names, namespaces, source paths and all existing `.meta`
  GUIDs are deliberately preserved so serialized Unity references continue to
  resolve. Only the name-based self-lookups (package root, self-test asset
  search, welcome package detection, test fixture dependency keys) changed.
- Old and new package identities must not be installed simultaneously because
  duplicate upstream assembly names would result; `docs/MIGRATION.md` defines
  the supported removal/add and rollback procedures.
- A scripted rollback against the pinned upstream package remains pending.

## P-008 — Fail closed when a ScriptableObject type has no MonoScript
- Status: implemented in Phase 5 after native save/reopen testing found a
  corrupted asset path.
- Unity writes `m_Script: {fileID: 0}` when the C# type is defined in a file
  whose name does not match the class; the asset looks usable until reload then
  loses its type. `scriptableobject/create` now requires
  `MonoScript.FromScriptableObject` to resolve before writing an asset and
  returns `script_asset_required` otherwise.
- This adds a safety rejection to the upstream command. It is needed for the
  Mano requirement that authoring operations fail without corrupting assets;
  the route's error behavior is tracked as a Mano modification.

## P-009 — Reject authoring states Unity cannot compile or serialise
- Status: implemented in Phase 5 after native smoke failures.
- `asmdef/create` and `asmdef/set-platforms` reject non-empty includePlatforms
  plus excludePlatforms (`platform_lists_exclusive`).
- `asmdef/create` and `asmdef/create-ref` reject a folder already containing
  any `.asmdef` or `.asmref` (`assembly_folder_conflict`).
- `prefab/add-gameobject` accepts the published `prefabPath` field as the
  parent; the legacy `parentPrefabPath` remains supported.
- These are additive fail-closed guards. They intentionally differ from the
  pinned upstream handlers where those handlers could leave a project unable to
  compile or silently ignore the documented argument. Native evidence is in the
  server repository Phase-5 smoke reports.

## P-011 — Terrain paint-layer accepts the schema's opacity parameter
- Status: implemented and verified via the server terrain-assets smoke (2026-12-24)
- `terrain/paint-layer` now accepts `opacity` (the documented tool-schema name)
  as well as the legacy `strength` spelling. Verified with opacity 0.25: the
  response reports strength 0.25 and the center/radius brush.

## P-010 — Terrain resize applies heightmap resolution before size
- Status: implemented and verified via the server terrain-tools smoke (2026-12-24)
- Unity rescales `TerrainData` X/Z dimensions when `heightmapResolution` changes.
  The resize route now applies the requested resolution first and the requested
  size last, so the returned/read-back dimensions match the caller's request.
- Verified on Unity 6000.6.0f1 batch-gpu: resize to 120x80x180 at resolution 33
  returns and reads back exactly that size/resolution (previously 60x80x90).

## P-003 — Optional integrations stay optional
- Status: accepted
- Package-gated families (ProBuilder, UMA, Amplify, Shader Graph, VFX Graph,
  MPPM, ParrelSync, memory profiler, etc.) must return structured
  `package_required`/`mode_required` evidence rather than faking support.

## P-012 — Terrain set-holes applies the documented xBase/yBase/holes region
- Status: implemented and verified via the server terrain details/holes/grid
  smoke (2026-12-24).
- The plugin `terrain/set-holes` handler now accepts `startX`/`startZ` plus a
  flat boolean array with `width`/`heightSize` (server-flattened) and also
  directly accepts 2D boolean rows. true = solid, false = hole. Bounds are
  validated against `holesResolution`; the response reports start/width/height,
  pointsSet and holesCut. The legacy circle form stays supported.
- The Rust tool layer previously refused the region because the plugin ignored
  it and cut a hole at the terrain centre; that refusal is removed once the
  plugin applied region semantics. Invalid hole-row shapes return
  `invalid_holes_region`. Verified with xBase 0/yBase 0 and
  `[[true,false],[false,true]]`: holesCut 2 and `GetHoles` readback
  True/False/False/True.
- Evidence: server `docs/evidence/phase-7/terrain-details-holes-grid-smoke.json`,
  `scripts/headless-terrain-details-holes-grid-smoke.mjs`, and server Rust tests.

## P-013 — Script-created TerrainData initialises detail resolution
- Status: implemented and verified via the server terrain details/holes/grid
  smoke (2026-12-24).
- `terrain/create` and `terrain/create-grid` now call
  `SetDetailResolution(1024, 16)` before asset creation; Unity script-created
  TerrainData otherwise starts with detailResolution 0. `terrain/add-detail-prototype`
  also initialises a zero resolution defensively. Paint/scatter/clear otherwise
  returned success with no stored cells.
- Verified: readback detail resolution 1024, paint 832 density sum, seeded
  scatter 262,167 pixels/sum 1,048,668, then clear sum 0.
- Evidence: server `docs/evidence/phase-7/terrain-details-holes-grid-smoke.json`.

## P-014 — Profiler frame-data resolves -1 and omitted frameIndex to latest
- Status: implemented and verified via the server Play Mode profiler smoke
  (2026-12-24).
- The tool schema documents frameIndex -1 as latest. The handler previously
  converted only an omitted argument to lastFrameIndex; explicit -1 hit the
  range check. It now defaults to -1 and maps any negative value to
  ProfilerDriver.lastFrameIndex before validation.
- Verified: Play Mode enter/pause/resume/stop with editor-state checks; latest
  frame via -1 and omitted frameIndex returned main-thread timing samples and
  hierarchy items. Frame Debugger events/detail remain headless-limited because
  batchmode produced no rendered Game-view events.
- Evidence: server `docs/evidence/phase-8/playmode-profiler-smoke.json`.

## P-015 — Memory snapshot resolves the Unity 6 UnityEngine.CoreModule API
- Status: implemented and verified via server optional-packages smoke
  (2026-12-24).
- Unity 6000.6.0f1 exposes `Unity.Profiling.Memory.MemoryProfiler` and its
  `CaptureFlags` in `UnityEngine.CoreModule`; the old plugin reflection looked
  only for `UnityEditor.Profiling.Memory.Experimental.MemoryProfiler` and
  reported the API absent.
- `MCPMemoryProfilerCommands.TakeMemorySnapshot` now tries the modern
  UnityEngine names before legacy namespaces. The modern 3-argument TakeSnapshot
  overload is called with CaptureFlags 0x1F; callbacks still report completion
  or failure.
- Verified with Memory Profiler 1.2.2: snapshotPath returned and a
  298,909,760-byte `.snap` was written; optional-packages smoke is 38 assertions.
  Snapshot contents were not parsed and the file was removed after sizing.
- Evidence (server repository):
  `docs/evidence/phase-7/optional-packages-smoke.json`; server decision D-029.

## P-016 — GUI-only screenshot/SceneView routes return structured headless mode_required
- Status: implemented and verified for structured headless response; GUI success
  unverified (2026-12-24).
- Routes sceneview/info, sceneview/set-camera, screenshot/game, screenshot/scene,
  screenshot/editor-window and graphics/scene-capture now return
  `success:false`, `code: mode_required`, `requiredMode: gui`, a reason and a
  safeAlternative when no interactive Editor UI exists. `screenshot/game`
  previously reported a scheduled success in batch mode even though no Game View
  rendered/wrote a file.
- Verified via server `scripts/headless-gui-mode-required-smoke.mjs` (10
  assertions): all six routes returned mode_required/gui/safeAlternative with no
  image payload; no screenshot files were created. GUI-mode success was not
  opened/verified. Evidence:
  `docs/evidence/phase-7/gui-mode-required-smoke.json`; server decision D-031.

## P-017 — Frame Debugger event/detail routes return mode_required when headless has no rendered events
- Status: implemented and verified for structured headless response; GUI success
  unverified (2026-12-24).
- Unity 6000.6.0f1 batch-gpu workers produce no rendered Game-view frame events
  (Play Mode included). `MCPProfilerCommands.GetFrameEvents` and
  `GetFrameEventDetails` now return `success:false`, `code:mode_required`,
  `requiredMode:gui`, reason and safe alternative when `Application.isBatchMode`
  and Frame Debugger event count is zero.
- Verified through server `scripts/headless-gui-mode-required-smoke.mjs`:
  `unity_debugger_events` and `unity_debugger_event_details` return the
  structured result (exit code 4) alongside the six scene/screenshot routes; smoke
  now 12 assertions. GUI event success unverified; headless profiler frame data
  and debugger enable/disable remain separately verified.
- Evidence (server repository):
  `docs/evidence/phase-7/gui-mode-required-smoke.json`; server decision D-035.

## P-018 — Runtime capture helper supports interactive trigger/readiness
- Status: implemented and verified through server smoke (2026-12-24); package
  version remains 2.42.0 (development).
- `Runtime/ManoPlayerCapture.cs` parses `-manoCaptureTrigger` and
  `-manoCaptureReady`. When a trigger is supplied, after `-manoCaptureFrames`
  it writes the ready file, waits up to 60s for the host-written trigger while
  the player keeps running, then waits two frames, captures via existing
  ScreenCapture logic, and exits. Ready-file and trigger-timeout failures use
  exit codes 4/3 and log `[mano-runtime-capture]` messages. Non-interactive
  capture behavior is unchanged.
- Verified with server `scripts/headless-player-input-smoke.mjs` (24
  assertions): a Space keydown delivered by the host changed the camera from
  magenta to green and wrote a marker; CLI and MCP interactive captures
  returned the green frame; missing inputs rejected. Evidence:
  `docs/evidence/phase-6/player-input-smoke.json`; server D-047.
- Limits: input is host-side Windows SendInput; the helper only synchronizes
  readiness/trigger and captures. Requires the player to be rebuilt after this
  package change; no mouse/text/continuous-session protocol is implemented.

## P-019 — Native PlayModeView switch route for live Editor views
- Status: implemented in package 2.43.0 (2026-12-25). Server feature: D-057.
- Added `editor/set-play-mode-view` (343 registered routes). It accepts
  `view: "game"|"GameView"` or `"simulator"|"SimulatorView"` and switches the
  selected Unity Editor PlayModeView. On Unity 2022.2+ it calls
  `UnityEditor.PlayModeWindow.SetViewType` and reads the result back with
  `GetViewType` through reflection (keeps the package's Unity 2021.3 API
  compilation compatibility). On older Editors, or if the API fails, it invokes
  the matching `Window/General/Game` or `Window/General/Device Simulator` menu
  item and reports `unverified:true` when only the menu was available. The
  result includes `success`, `target`, `apiAvailable`, `before`, `viewType`,
  `menuExecuted` and error details.
- The route changes no scene, prefab or asset data and does not enter Play
  Mode. The server's `manou view open`/`mano_view` prefers this native route and
  keeps the existing `unity_execute_code` path as a fallback for plugin 2.42.0.
- Package version 2.42.0 -> 2.43.0; route registry regenerated and checked.
  Native verification is recorded in server
  `docs/evidence/phase-11/view-window-smoke.json` and `docs/view-window.md`.
- Limits: Editor GUI only; Device Simulator requires its Unity module; a modal
  Editor dialog blocks bridge requests. No standalone player window.
