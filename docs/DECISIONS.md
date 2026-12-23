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

## P-005 — Additive Mano route
- `mano/worker-info` is read-only, present in the generated registry (339 total
  after Phase 3) and authenticated in managed mode. Baseline God parity remains
  338 routes; the additive route is tracked separately from the pinned upstream
  manifests.

## P-003 — Optional integrations stay optional
- Status: accepted
- Package-gated families (ProBuilder, UMA, Amplify, Shader Graph, VFX Graph,
  MPPM, ParrelSync, memory profiler, etc.) must return structured
  `package_required`/`mode_required` evidence rather than faking support.
