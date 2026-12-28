<div align="center">

<img src="docs/images/icon.png" width="72" alt="">

# RDPManager

**The Remote Desktop workspace for people who run servers.**<br>
Every session in one window. Every server in one tree. No password ever saved.

[![Release](https://img.shields.io/github/v/release/JoSeRvUs/RDPManager?label=release&color=3f3f46)](https://github.com/JoSeRvUs/RDPManager/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/JoSeRvUs/RDPManager/build.yml?label=build)](https://github.com/JoSeRvUs/RDPManager/actions/workflows/build.yml)
![Windows 11](https://img.shields.io/badge/Windows%2011-x64-3f3f46)
![.NET 10](https://img.shields.io/badge/.NET-10-3f3f46)

[**Download**](https://github.com/JoSeRvUs/RDPManager/releases/latest) ·
[Guide](docs/GUIDE.md) ·
[Security](docs/SECURITY.md) ·
[Architecture](docs/development/ARCHITECTURE.md) ·
[Release notes](docs/RELEASE-NOTES.md)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/main-light.png">
  <img src="docs/images/main-dark.png" alt="RDPManager with the connection tree and an open session">
</picture>

</div>

## At a glance

| | |
|---|---|
| **Sessions** | Tabs, side by side, in their own windows, or full screen, switched without reconnecting |
| **Library** | Folder tree with inherited settings, favourites, colours, search across everything |
| **Security** | No stored passwords, encrypted library, server identity checked before sign-in, drives never shared |
| **Reliability** | Lost sessions come back by themselves, also after a server restart |
| **CyberArk** | Optional: open your own servers through CyberArk's cloud gateway or PSM, without .rdp downloads |
| **Updates** | Checked daily, installed with two clicks, verified by checksum |
| **Footprint** | One per-user installer, no admin rights, no service, no telemetry |

**Contents:** [Sessions](#sessions) · [Connection library](#connection-library) · [Security](#security) · [Reliability](#reliability) · [CyberArk](#cyberark) · [Updates](#updates) · [Under the hood](#under-the-hood) · [Quick start](#quick-start) · [Build](#build-from-source)

---

## Sessions

RDPManager embeds the Remote Desktop engine that ships with Windows, so protocol support and compatibility are
Microsoft's own. Everything around the session is purpose-built.

<img src="docs/images/side-by-side.png" alt="Four sessions side by side">

- **Tabs** in the title bar, each with a status light. Drag to reorder.
- **Side by side** (<kbd>Ctrl</kbd>+<kbd>G</kbd>): all open sessions share the window. Each remote desktop is resized to its
  cell, not scaled.
- **Own window:** drag a tab out of the strip, as in a browser. The session stays connected; drag it back to dock it.
- **Full screen** (<kbd>F11</kbd>) on one or all monitors, with a slim bar at the top edge.
- **Ctrl+Alt+Del, Reconnect and Disconnect** are one click away and identical in every mode.
- **Open tabs return** at the next start, unconnected.

| Own window | Session details, on the tab |
|:---:|:---:|
| <img src="docs/images/own-window.png" width="560" alt="A session in its own window"> | <img src="docs/images/session-card.png" width="330" alt="Address, latency, resolution, sign-in and certificate of a session"> |

## Connection library

<img align="right" src="docs/images/tree.png" width="280" alt="The sample library as a tree">

- **Folders at any depth**, with a status light on every connected server.
- **Inheritance:** display, devices, gateway and security are set once on a folder and apply to everything below. A
  connection only stores what differs.
- **Icons and colours** per role or environment, to tell production from test at a glance.
- **Favourites** pinned to the top.
- **Connect all** opens a whole folder and asks once per account.
- **Search or connect** (<kbd>Ctrl</kbd>+<kbd>K</kbd>) filters by name, host, user, folder and tag. A host that isn't in the library
  connects right from the search field.
- **Import and export:** `.rdp` files and JSON libraries.
- **Fast editing:** rename in place, duplicate, drag and drop.

<br clear="right">

| Search | Connection | Inherited folder settings |
|:---:|:---:|:---:|
| <img src="docs/images/search.png" width="230" alt="Search results"> | <img src="docs/images/connection.png" width="330" alt="Connection editor"> | <img src="docs/images/folder.png" width="330" alt="Folder settings"> |

## Security

| Principle | Implementation |
|---|---|
| Passwords are never saved | Typed per session, held encrypted in memory while it is open, then wiped |
| The library is confidential | Library, settings and backups are encrypted for the Windows account (DPAPI) |
| Identity before sign-in | The server's certificate is checked **before** a password is sent; changed certificates are reported |
| No silent downgrade | Network Level Authentication is enforced where the server supports it |
| Least exposure | Local drives can't be shared; printers, smart cards and microphone are off by default |
| No data leaves the PC | No telemetry; the only own request is the update check on GitHub, which can be switched off |

Threat model and controls: [docs/SECURITY.md](docs/SECURITY.md).

## Reliability

- **Automatic restore:** a broken connection is noticed within seconds. RDPManager waits for the server, checks that it is
  still the same one, and signs in again without asking.
- **Clear causes:** "Host not found", "Account locked", "Unreachable", with the code in the log, instead of a generic error.
- **Safe storage:** atomic writes, five backups, and a damaged file is set aside, never overwritten.

## CyberArk

Optional, and invisible until switched on. For organisations that use CyberArk Identity with Privilege Cloud:

<img align="right" src="docs/images/cyberark.png" width="400" alt="CyberArk panel with the choice of accounts">

- **Sign in once** in the browser, with your organisation's own SSO and MFA.
- **Keep your own tree.** Servers open through CyberArk's cloud gateway (Secure Infrastructure Access) with a vaulted account.
- **No .rdp downloads:** each connection gets its own single-use token, requested at the moment of connecting.
- **Direct when needed**, for one server, a folder or everything.
- **PSM** is supported as an alternative route.
- **Presets** through Group Policy or Intune.

<br clear="right">

<img src="docs/images/connect-to-host.png" width="292" alt="A typed host, through CyberArk or directly">

Set-up and technical details: [docs/CYBERARK.md](docs/CYBERARK.md).

## Updates

<img align="right" src="docs/images/update.png" width="400" alt="Update panel in the title bar">

A download icon appears next to Settings only when there is a newer version. **Update** downloads it in the background,
**Restart** installs it and brings your tabs back. The file has to match the size and SHA-256 checksum published by GitHub.

<br clear="right">

## Under the hood

```mermaid
flowchart LR
    UI["<b>Desktop</b><br>Avalonia 12, MVVM"] --> Core["<b>Core</b><br>domain, settings inheritance,<br>disconnect classification"]
    UI --> Rdp["<b>Rdp</b><br>MsRdpEx over mstscax"]
    UI --> Storage["<b>Storage</b><br>atomic, DPAPI-encrypted JSON"]
    UI --> CA["<b>CyberArk</b><br>Identity, SIA, PSM"]
    Rdp --> Core
    Storage --> Core
    CA --> Core
    Rdp --> Win["Windows Remote Desktop engine"]
```

| | |
|---|---|
| Platform | Windows 11, x64 |
| Runtime | .NET 10, self-contained: nothing to install first |
| Remote Desktop | Windows' own `mstscax`, hosted through [Devolutions MsRdpEx](https://github.com/Devolutions/MsRdpEx) |
| Quality | About 400 automated tests, including simulated servers, broken networks and a simulated CyberArk; warnings are errors |
| Supply chain | Pinned packages with lock files, vulnerability audit in every build, releases built and attested by GitHub Actions |

More: [docs/development/ARCHITECTURE.md](docs/development/ARCHITECTURE.md).

## Quick start

1. Download **`RDPManager-<version>-setup.exe`** from the [latest release](https://github.com/JoSeRvUs/RDPManager/releases/latest) and run it. No admin rights are needed.
   The zip is the portable alternative.
2. Press <kbd>Ctrl</kbd>+<kbd>K</kbd>, type a host name and press <kbd>Enter</kbd>, or create a connection with <kbd>Ctrl</kbd>+<kbd>N</kbd>.

> [!NOTE]
> The setup is not code-signed yet, so Windows SmartScreen may ask: *More info › Run anyway*. Each release lists SHA-256
> checksums, and `gh attestation verify <file> --repo JoSeRvUs/RDPManager` proves where a file was built.

**Try it with sample data:** download `RDPManager-sample-library.json` from the release and import it with *Settings › Data ›
Import*. It has 225 made-up servers in 35 folders, the same as in the pictures here.

The [guide](docs/GUIDE.md) covers every function, all shortcuts and the settings for IT.

## Build from source

```powershell
winget install Microsoft.DotNet.SDK.10
pwsh build/build.ps1                                # restore, build, all tests
dotnet run --project src/RDPManager.Desktop         # Debug builds open a test library, never your own
pwsh build/package.ps1 -Installer                   # setup and zip (needs Inno Setup 6)
```

Details: [docs/development/DEVELOPMENT.md](docs/development/DEVELOPMENT.md).

## Licence

Copyright © 2026 JoSeRvUs. All rights reserved; see [LICENSE](LICENSE). Third-party components keep their own licences:
[THIRD-PARTY-NOTICES](build/THIRD-PARTY-NOTICES.txt).

RDPManager is an independent project. It is not affiliated with or endorsed by Microsoft or CyberArk; their names and marks belong
to their owners. All servers, people and desktops in the pictures are made up.
