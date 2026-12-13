# LECE binaries

LECE 1.6.11, the LocalExile Client Extender (formerly NativeMods), from https://github.com/LocalExile/LocalExile-ClientExtender
release `1.6.11` (matching `LECE-win-x64-v1.6.11.zip`, SHA-256 `f28d5dc4d353b88f02ba49fd62bcb656a973bdea3522b7a782ea61c8d793a0d6`). Its license and source are in that
repository.

| File | Goes to |
|---|---|
| `version.txt`, `version.dll` (the proxy that loads it), `LocalExile.ClientHost.dll` (the native shim) | `Client\` (`version.dll` also in `Client\nativemods-host\`) |
| `host/LocalExile.Client.Host.dll`, `.deps.json`, `host/LocalExile.Client.Sdk.dll`, `.xml` | `Client\nativemods-host\` |
| `host/addresses/*.json` | `Client\nativemods-host\addresses\` |
| `host/notices/*` | `Client\nativemods-host\notices\` |

Setup copies your .NET 10 runtime beside them, writes `LocalExile.Client.Host.runtimeconfig.json`, and records the
install in `Client\Mods\.extender-state.json` (as Waypoint does). Client mods go in `Client\Mods\<id>\`.
SHA-256: `version.dll` 9bdfc29345d094be08bf0b88f29e1f768669552dae6558cbe1b87d905c171eb8,
`LocalExile.ClientHost.dll` b7cf17af23466aff026d3dd504e54e73d7879a874f1cda73d4f933c0206e21bf.
