# UPM identity migration — `com.anklebreaker.unity-mcp` → `com.manostudio.unity-mcp`

Status: implemented in Phase 5 for the local derivative; validated with a
disposable Unity 6000.6.0f1 project (install, uninstall, reinstall).

## What changed

| Surface | Before (pinned upstream) | After (Mano derivative) |
|---|---|---|
| `package.json` name | `com.anklebreaker.unity-mcp` | `com.manostudio.unity-mcp` |
| `package.json` version | `2.41.5` | `2.42.0` |
| Display name | AnkleBreaker Unity MCP | Mano Unity MCP |
| Welcome root | `Packages/com.anklebreaker.unity-mcp` | `Packages/com.manostudio.unity-mcp` |
| Self-test search root | `Packages/com.anklebreaker.unity-mcp/Editor` | `Packages/com.manostudio.unity-mcp/Editor` |
| Bridge assembly names | `AnkleBreaker.UnityMCP.*` | **unchanged** |
| All `.meta` files / GUIDs | pinned baseline | **unchanged** |
| Source namespaces | upstream namespaces | **unchanged** |

Assembly names and every serialized GUID are deliberately preserved, so scene,
prefab, ScriptableObject and settings references that point at upstream types
continue to resolve. This package does not relicense upstream code. Attribution
and the upstream license remain in `LICENSE`, `NOTICE` and the README.

## Installing this derivative

From the local checkout:

```json
{
  "dependencies": {
    "com.manostudio.unity-mcp": "file:D:/ManoUnityMCP/mano-unity-mcp-plugin"
  }
}
```

or, once a remote fork exists and is authorized, its Git URL. Do not list both
package identities at once. They compile the same upstream assembly names and
Unity will report duplicate assemblies.

## Migration from the upstream package

1. Close every Unity Editor using the old bridge and stop any Node/legacy server.
2. In each project, remove `com.anklebreaker.unity-mcp` from
   `Packages/manifest.json`. If the old plugin was embedded in `Assets/`, remove
   that embedded copy as well (normally `Assets/AB/MCPForUnity`).
3. Remove stale `Packages/packages-lock.json` only if Unity fails to resolve the
   new package automatically; Unity normally rewrites it.
4. Add `com.manostudio.unity-mcp` (local path or approved Git URL).
5. Let Unity import, confirm the `Mano Unity MCP` package in Package Manager and
   run the plugin self-test.
6. Point `manou` at the project (`manou project add --path ...`) and start a
   managed batch worker. A GUI editor starts the bridge only under its normal
   settings; a managed worker requires the launch manifest.

No asset re-import or serialized-reference rewrite is expected because assembly
names and GUIDs did not change. Still back up the project or use version control
before migrating production projects.

## Rollback

Because the on-disk assets and serialized references did not change, rollback is
an identity/dependency change:

1. Close Unity and stop any managed worker for the project.
2. Remove `com.manostudio.unity-mcp` from `Packages/manifest.json`.
3. Remove the new local package entry if present.
4. Re-add the pinned upstream package
   (`com.anklebreaker.unity-mcp` at upstream tag `upstream-plugin-v2.41.5`, or the
   team's previously recorded `file:` path) and let Unity re-resolve.
5. Do not run both identities together during rollback.

The upstream commit `44f072f8f27042ce4f1d6642d8db7e5b11762247` remains reachable
through the `upstream` remote and the `upstream-plugin-v2.41.5` tag, so a
rollback package can be archived from git without reconstructing source.

## What is not covered

- No automated migration of arbitrary user scripts that reference the old
  package by its UPM name via `Packages/com.anklebreaker.unity-mcp/...` paths.
  Source files under the package normally resolve by assembly/type; string
  paths inside user code must be updated by the project owner.
- No automatic removal of a duplicate old embedded copy.
- No automatic rollback script; follow the manual steps above.
- GUI-mode smoke and package-manager operation under every Unity version remain
  separate validation work.
