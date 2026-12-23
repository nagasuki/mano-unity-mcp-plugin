# Mano Unity MCP Plugin — Progress

Pinned upstream plugin baseline: v2.41.5,
`44f072f8f27042ce4f1d6642d8db7e5b11762247`.
Companion server baseline: v2.36.0,
`a669788cd367de7f0b7bfd657a66807a9156628a`.

## Status

| Phase | State | Plugin work |
|---|---|---|
| 0 — Baseline | IN_PROGRESS | License/NOTICE + route generator check done; native baseline running |
| 3 — Batch bridge | pending | managed worker opt-in, role manifest/nonce, registry/heartbeat, endpoint auth, GUI/service guards |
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
