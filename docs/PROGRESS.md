# Mano Unity MCP Plugin — Progress

Pinned upstream plugin baseline: v2.41.5,
`44f072f8f27042ce4f1d6642d8db7e5b11762247`.
Companion server baseline: v2.36.0,
`a669788cd367de7f0b7bfd657a66807a9156628a`.

## Status

| Phase | State | Plugin work |
|---|---|---|
| 0 — Baseline | PASS | License/NOTICE, route generator 338 baseline, Node + 26 native suites |
| 3 — Batch bridge | IN_PROGRESS | Managed worker opt-in + manifest/nonce auth + registry + guards implemented; 10 cold `batch-gpu` launches and a `batch-cpu` worker pass (server Phase 6); GUI regression pending |
| 4 — Supervisor hooks | PASS | Authenticated safe-exit route added; 342 routes (338 upstream + 4 additive); compile + supervisor lifecycle smoke pass |
| 5 — Authoring parity | PASS (headless scope) | 116/116 authoring tools exercised; capability matrix 115 batch-gpu verified + 1 blocked (GUI-only SceneView focus); animation/UI/prefab/edge routes and headless EditMode/PlayMode test runs pass via CLI and MCP `_meta.project` |
| 6 — Native previews | IN_PROGRESS | Additive `preview/ui` + deferred `preview/uitk` routes and `mano_preview_ui`: isolated uGUI prefab/scene, TMP LiberationSans SDF and **UI Toolkit prefab+scene UIDocument** captures decoded, scene/open/untitled guards, approximate labels, source hashes unchanged; `Runtime/ManoPlayerCapture.cs` helper added for composed player-frame capture via `manou player capture`; UI Toolkit runtime interaction, state variants and interactive player input pending |
| 7+ | pending | advanced/execution/workbench/release |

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
- Package identity migration was completed in Phase 5 (see below).
- No native verification of the Rust server's full route catalog yet.

### Plugins checkpoint
- Plugin: pending commit `feat(batch-bridge): enable safe managed Unity batch workers`.
- Server: unchanged, `d1a76ee78cb4883102a52eb67541fbedbc938cac`.

### Next task
Phase 4 — add safe worker shutdown/drain support where needed, then implement the
shared native supervisor daemon, worker lifecycle, memory metrics, compile/reload
recovery and CLI integration.

## Phase 4 — Supervisor shutdown hooks

State: **PASS** (plugin-side hooks)

### Changes
- Added authenticated route `mano/worker-exit` (write route; requires POST and
  managed-worker token) and `MCPManagedWorker.RequestSafeExit`.
- Safe-exit rules:
  - refuses while `EditorApplication.isCompiling`/`isUpdating`, or when Play Mode
    is active or changing;
  - refuses any unnamed dirty scene (`unnamed_dirty_scene`), without exception;
  - refuses dirty named scenes unless `saveNamedScenes=true` or
    `discardUnsaved=true` is explicitly supplied (`dirty_scenes`);
  - when saving, saves each named dirty scene plus `AssetDatabase.SaveAssets()`
    and fails closed on save failure;
  - exits via `EditorApplication.Exit(0)` after a 0.5 s main-thread tick so the
    queue ticket response can flush. Native `OnQuitting` unregisters the registry
    entry.
- Regenerated `MCPBridgeServer.Routes.g.cs`: **340 routes**. Additive Mano routes
  are now `mano/worker-info` (read-only) and `mano/worker-exit` (write).
- Compile validation in the disposable Unity 6000.6.0f1 fixtures: zero errors.
- Supervisor integration smoke (server repo) exercised dirty unnamed refusal,
  named dirty discard, safe exit with exit code 0, no forced kill in daemon
  teardown, idle auto-stop and daemon shutdown.

### Tests/commands
- `node tools~/generate-routes.mjs --check` → 340 routes.
- Unity batch compile via disposable fixture (`-batchmode -nographics -quit`) →
  exit 0.
- Managed-worker smoke from Phase 3 remains valid; the new safe-exit route was
  exercised end to end by server `manou worker stop` / `daemon stop`.

### Issues / not executed
- No in-daemon detection of active Unity Test Runner jobs during safe exit yet;
  test/job leases are enforced by the supervisor only for its own leases.
  This must be closed before claiming a durable job system.
- `saveNamedScenes` does not save dirty prefab-stage or arbitrary non-scene
  assets beyond `AssetDatabase.SaveAssets()`.
- GUI regression and graphics-null-device tests remain pending as in Phase 3.

### Checkpoint
- Plugin: `c853d07575ef308352cd1e1e80a3e6df4f638d13` — `feat(worker): add authenticated safe worker-exit route`.
- Server: `a9953888d82af281d1fcb44bad9de5aaeb28e58c` — `feat(worker-lifecycle): implement shared supervisor and compilation recovery`.

## Phase 5 — Native authoring parity (headless scope PASS)

State: **PASS (headless scope)** — the user clarified that the product must
work without opening the interactive Unity Editor while still editing
scenes/prefabs and running tests. All 116 authoring tools were exercised on a
managed Unity 6000.6.0f1 batch-gpu worker; the capability matrix now records
115 native-verified tools and only the visual-only SceneView camera route
(`selection/focus-scene-view`) is blocked as GUI-only with a structured
`mode_required` reply and safe alternative. Headless EditMode/PlayMode tests and
MCP stdio `_meta.project` routing were verified in the server repository (see
server `docs/HEADLESS.md` and `docs/evidence/headless/`). Full upstream GUI-mode
parity remains a separate, explicitly unverified caveat.

### UPM identity migration (completed)
- `package.json`: `name` → `com.manostudio.unity-mcp`, `version` → `2.42.0`,
  displayName → `Mano Unity MCP`, description/linkage updated for the Mano server.
- Self-references updated without touching existing GUIDs:
  - `Editor/MCPSelfTest.cs` package-asset search root,
  - `1-Scripts/Editor/Welcome/MCPForUnity.welcome.json` `packageRoot`,
  - `1-Scripts/Editor/Welcome/welcome-catalog.json` package detect entry,
  - route-test fixture dependencies in `tools~/managed-worker-smoke.ps1` and
    `tools~/validate-unity.ps1`.
- Assembly names deliberately remain `AnkleBreaker.UnityMCP.Editor`,
  `AnkleBreaker.UnityMCP.UMA.Editor`, `UnityMCP.Editor.Welcome`, and every
  existing `.meta` GUID is unchanged. No existing `.meta` file was modified.
- Side-by-side installation of old and new package ids is unsupported because the
  upstream assembly names would collide; `docs/MIGRATION.md` documents install,
  migration, rollback and limitations. New generated `docs/MIGRATION.md.meta` is
  additive only.
- Native disposable-fixture validation (Unity 6000.6.0f1):
  - fresh install under the new id: Unity compile exit 0, worker smoke passed
    (manifest auth 401→200, generation 1, native scene create/move/save/reopen,
    normal CI batch exclusion);
  - uninstall: Unity exit 0, package assembly removed, new id gone from
    `packages-lock.json`;
  - reinstall: Unity exit 0, assembly and lock entry restored, worker smoke
    passed again with generation 1.
- Route generator check after all changes: **340 routes**, up to date.
- Evidence: `Documentation~/validation/phase-5-upm-identity.json`.

### ScriptableObject asset-integrity guard (Mano safety fix)
- Native testing exposed an upstream failure: creating a ScriptableObject
  asset for a type defined in a `.cs` file whose name did not match the class
  produced an asset with `m_Script: {fileID: 0}`. It worked in the same domain
  but lost its type and any scene references after save/reopen.
- `MCPScriptableObjectCommands.CreateScriptableObject` now calls
  `MonoScript.FromScriptableObject` before creating the asset. If no MonoScript
  exists it destroys the temporary instance and returns
  `code: "script_asset_required"` with a corrective message; no asset is
  written.
- Native verification after the fix:
  - correctly filed `ManoProbeSO.cs` → `ManoProbeSO.asset`, referenced from a
    MonoBehaviour in the scene; save/reopen preserved detail and reference;
  - mismatched `ManoMismatchedSO` class in `ManoAuthoringProbe.cs` → route
    refused with a MonoScript-required error and no `.asset` file was created;
  - full details run: 94 supervisor tool calls, 60 unique tools, 4 explicit
    assertions, final status pass (server repository script/evidence).
- This is an intentional additive safety guard, not an upstream parity claim.

### Additional Phase-5 guard fixes found during native smoke
- `asmdef/create` and `asmdef/set-platforms` now refuse to write both
  includePlatforms and excludePlatforms (Unity would reject the project with
  "Both 'excludePlatforms' and 'includePlatforms' are set."). Error code
  `platform_lists_exclusive`; the file is not rewritten.
- `asmdef/create` and `asmdef/create-ref` now refuse more than one
  `.asmdef`/`.asmref` in the same folder (Unity error: "Folder ... contains
  multiple assembly definition files"). Error code `assembly_folder_conflict`.
  The asmref smoke now creates its reference in a separate folder.
- `prefab/add-gameobject` now honours the schema's documented `prefabPath` as a
  fallback for the legacy undocumented `parentPrefabPath`, so adding a child
  under a nested prefab object no longer silently attaches it to the root.
- Native prefab smoke (server repository
  `docs/evidence/phase-5/prefab-smoke.json`): 88 calls, 30 unique tools, 28
  assertions, pass. Covers all 18 prefab asset/variant tools and
  `gameobject_delete`, including nested prefab variant override propagation,
  apply/revert/transfer variant overrides, instance apply/revert overrides,
  unpack, reference wiring/clear, and add/remove prefab components/children.
- Coverage is now 86/116 authoring tools; remaining are 25 animation and 5 UI
  tools. No capability-matrix entry is promoted yet.
- Animation smoke (server repository `docs/evidence/phase-5/animation-smoke.json`):
  64 calls, 29 unique tools including all 25 animation tools, 24 assertions,
  pass. Controllers/layers/parameters/states/transitions/blend trees, clip
  settings, keys and events, Pptr curve, and Animator assignment were verified.
- UI authoring smoke (`docs/evidence/phase-5/ui-authoring-smoke.json`): 26 calls,
  9 unique tools including all 5 UI tools, 11 assertions, pass. Canvas modes,
  seven UGUI element types, text/image set, counts, and save/reopen persistence
  were verified. Observed quirk: a camera-mode Canvas serializes
  `m_RenderMode=1` but `Canvas.renderMode` returns Overlay until `worldCamera`
  is set; the smoke verifies the native component property instead of trusting
  the route's summary text.
- Final authoring coverage report:
  server `docs/evidence/phase-5/authoring-coverage.json` — 116/116 tools touched,
  115 batch-gpu successes, 1 GUI-mode-required (`unity_selection_focus_scene_view`).
- Edge-case smoke (server `docs/evidence/phase-5/edge-cases-smoke.json`): 31
  calls, 10 unique tools, 12 assertions, pass. Verifies duplicate-name lookup by
  path/instanceId, inactive object lookup and includeInactive search, save/reopen
  persistence of both, and in-session Undo.
- Capability matrix promotion (server `scripts/build-native-authoring-report.mjs`
  + `promote-native-capability.mjs`): 115 native-verified entries (batch-gpu) and
  1 blocked GUI-mode entry; 235 implemented_unverified + 11 unverified remain.
  The contract-only updater now refuses to downgrade verified/blocked entries.
- `selection/focus-scene-view` in batch now returns a structured
  `mode_required` response: `requiredMode: "gui"`, reason, safe alternative and
  error text. The CLI maps structured mode/package/version requirements to exit
  code 4. The route remains blocked for full upstream GUI parity until GUI mode
  can be verified; the headless Phase-5 scope is PASS.

### Native UI preview routes (Phase 6: uGUI, TMP, UI Toolkit prefab/scene)

- Added `Editor/MCPPreviewCommands.cs` (+ `.meta`) and additive bridge routes
  `preview/ui` (sync uGUI) and deferred `preview/uitk` (UI Toolkit);
  `MCPBridgeServer.Routes.g.cs` regenerated to **342 routes** (338 upstream +
  `mano/worker-info` + `mano/worker-exit` + `preview/ui` + `preview/uitk`).
- Input slice: uGUI prefab asset path **or** scene asset path + explicit
  width/height (the MCP layer enforces exactly one). Prefab input creates a
  temporary additive scene, makes it active only for the capture and instantiates
  a prefab copy there. Scene input refuses an already-open source scene, opens
  the scene additively as its own isolated copy and makes it temporarily active.
  Active ScreenSpaceOverlay canvases on the copy are converted to
  ScreenSpaceCamera with a private camera, canvas/layout updates are forced
  (optional TMP `ForceMeshUpdate` by reflection), and the capture renders to a
  RenderTexture then encodes PNG. Cleanup destroys preview objects/textures,
  restores `RenderTexture.active` and the previous active scene, and closes the
  temporary scene without saving. No source prefab/scene file is saved.
- Prefab input now returns structured `active_scene_unsaved` when the active
  scene is untitled/unsaved, because Unity refuses additive scene creation from
  it; no generic failure or prompt is left in batch.
- Overlay-canvas conversion is labeled approximate: the route result includes
  `convertedOverlayCanvases`, `approximate` and `approximationReason`; the MCP
  metadata exposes `approximate:true` when any ScreenSpaceOverlay canvas was
  converted, and notes this is not an exact composed Game View capture.
- UI Toolkit path: the sync uGUI route detects `UIDocument`-only content and
  returns `ui_toolkit_required`; the MCP server retries through the deferred
  `preview/uitk` route (`CaptureUiToolkitDeferred`). That route opens/instantiates
  an isolated additive copy (prefab or scene), replaces each UIDocument's
  PanelSettings with an isolated copy (per original asset) whose `targetTexture`
  is a RenderTexture, waits 10 `EditorApplication.update` frames for the native
  runtime panel, reads RGBA pixels, then restores/closes without saving. UGUI and
  UI Toolkit result metadata differ (`renderer`, `kind`, `approximate`).
- Verified through the server MCP smoke on Unity 6000.6.0f1 batch-gpu:
  - prefab and scene inputs each returned 2 PNG blocks for 320x180/1280x720 with
    matching IHDR dimensions and per-size `ui-prefab-capture` / `ui-scene-capture`
    metadata;
  - decoded 1280x720 pixels: black corner, magenta swatch interior [255,0,255],
    220 sampled white legacy Text pixels in the label region; at 320x180 the
    swatch covers the viewport (corner magenta);
  - prefab and scene SHA-256 unchanged after capture; the current scene kept
    `PreviewCanvas` for prefab input; scene input restored the previous active
    scene with no preview-only objects; an already-open scene returned
    structured `scene_already_open`; missing prefab returned `asset_not_found`;
    non-default state was rejected.
  - TMP label (LiberationSans SDF) rendered 189 sampled white pixels in both
    prefab and scene captures; the smoke imports official TMP Essential
    Resources through native `AssetDatabase.ImportPackage` when missing.
  - UI Toolkit prefab (UXML inline styles + native PanelSettings asset,
    UIDocument prefab) **and scene input** rendered at 320x180 and 640x360 with a
    blue `[0,0,255]` background, 426 sampled yellow Label pixels,
    `ui-toolkit-prefab-capture`/`ui-toolkit-scene-capture` metadata, unchanged
    prefab/scene/UXML/PanelSettings hashes and restored previous active scene.
  - dedicated smoke: 61 assertions; overlay conversion labels, TMP, UI Toolkit
    prefab+scene and active-scene guard were asserted. The current scene was
    saved to a scratch asset before UI Toolkit prefab capture.
- TMP is an optional dependency: initial probes without TMP resources failed
  inside `TMP_Settings`; with TMP Essential Resources imported, TMP rendering is
  verified. Custom TMP fonts/fallback/sprite/rich-text states remain unverified.
- Evidence (server repository):
  `docs/evidence/phase-6/ui-prefab-preview-smoke.json`,
  `docs/evidence/phase-6/ui-toolkit-preview.json`,
  `docs/evidence/phase-6/tmp-fixture-verification.json` and
  `scripts/headless-ui-preview-smoke.mjs`. The server capability matrix records
  `mano_preview_ui` as `implemented_unverified` because state variants and
  runtime preview remain pending.

### Optional runtime player capture helper (Phase 8 support)

- Added `Runtime/ManoPlayerCapture.cs` and
  `Runtime/Mano.UnityMcp.Runtime.asmdef` (assembly `Mano.UnityMcp.Runtime`), a
  dormant player-build helper activated only by `-manoCapturePath` and
  `-manoCaptureFrames`. It waits a few frames, captures the composed frame with
  `ScreenCapture` (texture method, file fallback), writes PNG, logs
  `[mano-runtime-capture] ...`, and quits the player with exit 0/1.
- The assembly must be included in player builds; projects pick it up from the
  package without referencing it from scene code. Builds made before this
  helper was added must be rebuilt. Batchmode player capture wrote black pixels
  in the tested environment; composed frames require an explicit windowed
  D3D11 player, which `manou player capture` launches.
- Verified end-to-end on Windows 11 x64, Unity 6000.6.0f1,
  StandaloneWindows64 Release: Editor-authored magenta camera + blue uGUI
  overlay scene, built player, CLI capture, 12 assertions, 320x1080 PNG with
  magenta corner and blue center, player exit 0. Evidence (server repository):
  `docs/evidence/phase-8/player-capture-helper-smoke.json` and
  `scripts/headless-player-capture-smoke.mjs`. No Unity Editor GUI window is
  opened; the explicit player window is short-lived.

### Graphics-device capture guard and batch-cpu verification (Phase 6)

- `MCPGraphicsCommands` now checks for a usable graphics device at every
  offscreen capture entry point (game camera, scene camera, asset preview
  sync/async) and returns a structured result instead of attempting rendering:
  `{ success:false, code:"gpu_required", requiredMode:"batch-gpu",
  safeAlternative:"..." }`.
- Verified via the server's MCP smoke on Unity 6000.6.0f1:
  - `mano_worker` switch moved the project from batch-gpu to a **batch-cpu**
    worker (generation 2, launched with `-nographics`);
  - the worker bridge remained responsive and MCP `mano_worker status` reported
    `mode:"batch-cpu"`;
  - `mano_preview_scene` and direct `unity_graphics_game_capture` both returned
    structured `gpu_required` JSON with no image block and no hang;
  - 40 recorded MCP steps / 57 assertions passed, including the earlier
    batch-gpu scene/preview/test checks.
- Evidence (server repository):
  `docs/evidence/phase-6/no-gpu-capture.json` and
  `docs/evidence/headless/mcp-project-routing-smoke.json`.

### Headless test-runner dirty-scene guard (Phase-6 discovery)

- Native MCP smoke exposed a batch-mode hazard: starting EditMode tests while
  an open scene was dirty triggered Unity Test Framework
  `SaveCurrentModifiedScenesIfUserWantsTo` → `DisplayDialog` in batch mode,
  blocking the worker main thread indefinitely.
- `MCPTestRunnerCommands.RunTests` now checks open scene dirty flags when
  `Application.isBatchMode` and returns a structured result before invoking
  `TestRunnerApi`: `{ success:false, code:"scene_dirty", error, requiredMode,
  dirtyScenes, safeAlternative }`.
- Verified via MCP on Unity 6000.6.0f1 batch-gpu:
  - dirty-scene test call refused early with `isError=true`/`code=scene_dirty`
    and `dirtyScenes` naming the saved-but-modified scene;
  - after `unity_scene_save`, the same EditMode test job succeeded (1 passed,
    0 failed);
  - no save dialog or worker hang occurred.
- Evidence (server repository):
  `docs/evidence/headless/test-runner-dirty-scene-guard.json` and
  `docs/evidence/headless/mcp-project-routing-smoke.json`.
- Scope: this guard is batch-only; interactive Unity's normal save prompt is
  unchanged.

### Phase 5 checkpoint (partial/historical)
- Plugin: `54633fd026a3929ff9407d3fb099199699192c9c` — `feat(upm): migrate package identity to com.manostudio.unity-mcp`.
- Server: `665a96459eec5b4c0b89bdffd8fbc78a56611efe` (Phase-5 authoring smoke commit `da70ee0e5e10019f8b2c9f64f701fff66d8c7602` plus compiler-error recovery evidence).

### Remaining caveats (headless scope)
- Exhaustive per-route error/persistence/guard matrices beyond the recorded
  smokes; full upstream GUI-mode parity.
- Scripted rollback run against the pinned upstream package.
- Later-phase native preview (UI/runtime) and execution work tracked in the
  server repository.
- The shared worker/supervisor smoke and authoring smokes are evidenced here;
  full upstream parity is not claimed.

## Phase 7 — Advanced native parity (in progress)

### Terrain resize ordering fix
- `Editor/MCPTerrainCommands.cs` now applies `heightmapResolution` before the
  requested width/height/length. Unity rescales TerrainData X/Z when the
  heightmap resolution changes after size; the old order returned 60x80x90 for
  a 120x80x180/33 request.
- Verified through the Rust CLI advanced-tool gateway on a batch-gpu worker:
  `unity_terrain_resize` returns and `unity_terrain_info` reads back
  120x80x180 at resolution 33.
- Evidence (server repository):
  `docs/evidence/phase-7/terrain-tools-smoke.json` and
  `scripts/headless-terrain-tools-smoke.mjs`.

### Terrain paint-layer opacity fix
- `terrain/paint-layer` now resolves the schema's `opacity` argument (falling
  back to `strength` for older callers), avoiding a silent default-strength paint.
- Verified through the Rust CLI gateway with opacity 0.25; the response reports
  strength 0.25 and the requested center/radius, and layer create/info/fill/remove
  plus tree-prototype/manual tree placement/clear/remove pass in the same smoke.
- Evidence (server repository):
  `docs/evidence/phase-7/terrain-assets-smoke.json` and
  `scripts/headless-terrain-assets-smoke.mjs`.

### Terrain details, holes/grid fixes

- `terrain/set-holes` now accepts the documented region form. The Rust server
  maps `xBase`/`yBase` and flattens the 2D `holes` boolean rows; the plugin
  applies the region in one `TerrainData.SetHoles` call and returns
  start/width/points/holesCut metadata. The legacy circle form
  (`x`/`z`/`radius`/`fill`) remains supported. The old path silently ignored the
  region and cut at the terrain centre, so the server used to refuse it.
- Script-created `TerrainData` (single terrain and grid tiles) now gets
  `SetDetailResolution(1024, 16)`; previously `detailResolution` was 0 and
  paint/scatter reported success while storing no detail cells.
  `terrain/add-detail-prototype` also initialises a zero resolution
  defensively.
- Verified via the server `scripts/headless-terrain-details-holes-grid-smoke.mjs`
  on Unity 6000.6.0f1 batch-gpu: paint sum 832, seeded scatter 262,167 painted
  pixels (sum 1,048,668), clear sum 0; region holes read back
  `True,False,False,True` at resolution 128 with 2 cut holes and the circle
  fill still works; 2x2 grid created four tiles and neighbor readback matched
  the assignment.
- Evidence (server repository):
  `docs/evidence/phase-7/terrain-details-holes-grid-smoke.json`,
  `docs/evidence/phase-7/rust-checks-terrain-holes.json`.

### Play Mode profiler frame-index fix

- `profiler/frame-data` now resolves `frameIndex:-1` (the schema default for
  "latest") and an omitted frameIndex to `ProfilerDriver.lastFrameIndex`.
  Previously the schema default reached the range check unchanged and returned
  "Frame -1 out of range".
- Verified via server `scripts/headless-playmode-profiler-smoke.mjs` on Unity
  6000.6.0f1 batch-gpu: Play Mode play/pause-toggle/stop transitions were
  checked through editor state; with the profiler enabled, both explicit -1 and
  omitted frame indexes returned the latest main-thread frame with timing
  samples and hierarchy items (PlayerLoop, UpdateScene, BatchModeUpdate, ...).
- Headless limitation: Frame Debugger enable/disable works, but no Game-view
  frame render is produced in batchmode, so `debugger/events` remained empty
  even while playing; event and event-detail tools still need a rendered frame
  or an interactive Game view.
- Evidence (server repository):
  `docs/evidence/phase-8/playmode-profiler-smoke.json`.

### Memory Profiler snapshot API discovery

- `Unity.Profiling.Memory.MemoryProfiler` and `CaptureFlags` live in
  `UnityEngine.CoreModule` on Unity 6000.6.0f1; the old experimental editor
  namespaces are absent. `MCPMemoryProfilerCommands.TakeMemorySnapshot` now
  tries the modern UnityEngine type/flags first and retains legacy fallbacks.
- Verified with Memory Profiler 1.2.2 via the server
  `headless-optional-packages-smoke.mjs`: returned a snapshot path and wrote a
  298,909,760-byte `.snap` file (38 assertions; file removed after sizing).
- Evidence (server repository):
  `docs/evidence/phase-7/optional-packages-smoke.json`.

### GUI-only headless mode_required routes

- Six visual routes now return a structured `mode_required` result
  (`requiredMode: gui`, reason, safeAlternative) in batch/headless workers:
  scene-view info/camera, Scene View/EditorWindow/Game screenshots and graphics
  scene capture. `screenshot/game` no longer reports a scheduled success without
  a rendered Game View.
- Verified via server `scripts/headless-gui-mode-required-smoke.mjs` (10
  assertions; no image payloads or screenshot files). GUI-mode success remains
  unverified; `unity_graphics_game_capture` remains the verified offscreen
  alternative. Evidence:
  `docs/evidence/phase-7/gui-mode-required-smoke.json`.

### Frame Debugger headless mode_required

- Batch-gpu workers produce no rendered Game-view Frame Debugger events (even
  during Play Mode). `debugger/events` and `debugger/event-details` now return a
  structured `mode_required` (`requiredMode: gui`) result with a safe
  alternative when the event count is zero in batch mode. Enable/disable and
  non-empty event paths are unchanged.
- Verified via server `scripts/headless-gui-mode-required-smoke.mjs` (now 12
  assertions); both routes return mode_required/gui, no image payloads, CLI exit
  4. Evidence: `docs/evidence/phase-7/gui-mode-required-smoke.json`; server D-035.

### Interactive player capture

- `ManoPlayerCapture` now supports `-manoCaptureTrigger`/`-manoCaptureReady`:
  it ready-signals after initial frames, waits for a host-written trigger, then
  captures and exits. Verified via server `scripts/headless-player-input-smoke.mjs`
  (24 assertions; real Space keydown changed the camera to green and wrote a
  marker in CLI and MCP runs); evidence
  `docs/evidence/phase-6/player-input-smoke.json`; server D-047.

### Live Editor view switching (2.43.0)

- Added `editor/set-play-mode-view` (route count 342 -> 343): switches the
  selected Editor PlayModeView to GameView or Device Simulator via the public
  `UnityEditor.PlayModeWindow` API when present (reflection for 2021.3 API
  compilation compatibility), with a `Window/General/...` menu fallback and
  read-back verification. No scene/assets/Play Mode changes.
- Package version bumped to 2.43.0. Used by server `manou view open` /
  `mano_view` (server D-057, now D-058 route preference with execute-code
  fallback for 2.42.0). Native verification evidence lives in the server repo
  under `docs/evidence/phase-11/`.
