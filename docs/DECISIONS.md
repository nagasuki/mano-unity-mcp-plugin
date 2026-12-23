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
- Status: accepted design (implementation in Phase 3)
- Keep both pinned `Application.isBatchMode` early returns by default.
- A managed worker is admitted only via a private launch manifest/nonce and
  native identity checks; AssetImportWorker and ordinary CI batch jobs are
  rejected. GUI/news/welcome paths remain suppressed for managed workers.
- Do not hand-edit `MCPBridgeServer.Routes.g.cs`; regenerate via
  `node tools~/generate-routes.mjs`.

## P-003 — Optional integrations stay optional
- Status: accepted
- Package-gated families (ProBuilder, UMA, Amplify, Shader Graph, VFX Graph,
  MPPM, ParrelSync, memory profiler, etc.) must return structured
  `package_required`/`mode_required` evidence rather than faking support.
