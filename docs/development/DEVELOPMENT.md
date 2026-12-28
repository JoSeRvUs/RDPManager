# Development

## Layout

```
src/
  RDPManager.Desktop/                 app: views, view models, composition root
  RDPManager.Core/                    domain model and contracts, no UI and no Windows dependencies
  RDPManager.Storage/                 encrypted, atomic persistence and migrations
  RDPManager.Rdp/                     Remote Desktop engine (MsRdpEx over mstscax)
  RDPManager.Integrations.CyberArk/   Identity sign-in, accounts, Secure Infrastructure Access, PSM
tests/                                a test project for each, a server and network simulator, a gateway check with the real engine
tools/                                end-to-end runner, sample library, pictures
samples/                              demo (225 connections) and large (1,119 connections, edge cases)
build/                                build, packaging, installer
```

## Build and test

```powershell
pwsh build/build.ps1
```

Restores, builds with warnings as errors, and runs all tests. The .NET version is pinned in `global.json`, packages in
`Directory.Packages.props` and the lock files.

**Debug builds** always open a copy of `samples/large`; the title says "(test library)". Your own library is not touched.

| Variable | Effect (not in packaged builds unless noted) |
|---|---|
| `RDPMANAGER_DATA_DIR` | Folder for library, settings and logs (also in packaged builds) |
| `RDPMANAGER_SNAPSHOT_DIR` | Draws the windows to PNG files there |
| `RDPMANAGER_AUTOCONNECT` | Opens the connection with this name at start |
| `RDPMANAGER_EXIT_AFTER_SECONDS` | Closes by itself |
| `RDPMANAGER_START_OFFSCREEN` | Starts outside the visible screen |

End-to-end tests against a real computer: [TESTING.md](TESTING.md).

## Sample libraries and pictures

```powershell
pwsh tools/New-SampleLibrary.ps1 -OutputDirectory samples/demo -Small
pwsh tools/New-SampleLibrary.ps1 -OutputDirectory samples/large
pwsh tools/New-Pictures.ps1
```

The pictures in `docs/images` are the real windows with the demo library and simulated sessions. Every test run draws them too.

## Release

1. Set `Version` and `InformationalVersion` in `src/RDPManager.Desktop/RDPManager.Desktop.csproj`.
2. Add a section `## <version>` to [RELEASE-NOTES.md](../RELEASE-NOTES.md).
3. Push the tag `v<version>`.

GitHub Actions (`.github/workflows/release.yml`) tests, builds the setup and the zip, attests them and publishes the release. Installed
apps offer it within a day. They need the asset `RDPManager-<version>-setup.exe`; GitHub adds its checksum by itself. A version like
`1.1.0-preview` becomes a pre-release, which only preview builds are offered.

Locally: `pwsh build/package.ps1 -Installer` (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)).
