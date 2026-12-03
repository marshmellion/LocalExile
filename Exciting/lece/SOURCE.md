# LECE binaries

LECE 1.2.4, the LocalExile Client Extender (formerly NativeMods), from https://github.com/LocalExile/LocalExile-ClientExtender
at commit `d5f5dea0fdcd5ef35d36706c2c55c02d2b5e8b59` (the build Waypoint installs). Its license and source are in that
repository.

| File | Goes to |
|---|---|
| `version.dll` (the proxy that loads it), `LocalExile.ClientHost.dll` (the native shim) | `Client\` (`version.dll` also in `Client\nativemods-host\`) |
| `host/LocalExile.Client.Host.dll`, `.deps.json`, `host/LocalExile.Client.Sdk.dll`, `.xml` | `Client\nativemods-host\` |
| `host/addresses/3.29.3c.json`, `3.29.3d.json` | `Client\nativemods-host\addresses\` |

Setup copies your .NET 10 runtime beside them, writes `LocalExile.Client.Host.runtimeconfig.json`, and records the
install in `Client\Mods\.extender-state.json` (as Waypoint does). Client mods go in `Client\Mods\<id>\`.
SHA-256: `version.dll` 284cbc9aae5949e8db5744352bf4df30969854e50bdd553ba63316fd5fa7dbd2,
`LocalExile.ClientHost.dll` b85c036ec13cf06f0e47fbeb09a30cf786b30767e354a8de67dd90e75ff1b83f.
