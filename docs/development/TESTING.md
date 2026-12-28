# Test strategy

A feature is not done until it is tested (see the Definition of Done).

## 1. Layers

| Layer | Project | Tools | What |
|---|---|---|---|
| Unit | `RDPManager.Core.Tests` | xUnit v3 | Settings inheritance, state machine (with a fake `ISessionHost` and fake `TimeProvider`), reconnect policy, search/filter, validation |
| Unit | `RDPManager.Rdp.Tests` | xUnit v3 | `.rdp` parser (including real PSM samples with redacted secrets), property mapping, **disconnect classification table** |
| Unit + integration | `RDPManager.Storage.Tests` | xUnit v3, temp dirs | Atomic writes, kill-during-save, corrupt-file quarantine, schema migrations, encryption (DPAPI) and the library migration that removes saved passwords |
| Contract | `RDPManager.Integrations.CyberArk.Tests` | xUnit v3, `SimulatedCyberArk` | Auth flow A state transitions, refresh, PSMConnect handling, error mapping (401/403/409/429), recorded response shapes |
| UI | `RDPManager.Desktop.Tests` | Avalonia.Headless.XUnit | View-model behaviour, view smoke tests, keyboard navigation, accessibility names present |
| Security | in each project | xUnit | **Redaction tests:** fake secrets in → log sink contains none. Exports contain no secrets |
| Simulated faults | `RDPManager.Desktop.Tests` (`SessionSimulationTests`) | `SimulatedHost`, `Simulation` | The whole app with a scripted network and engine: every way a session can start, fail, break, come back and end |
| Simulated servers | `RDPManager.Rdp.Tests` with `RDPManager.Simulator` | `FakeRdpServer`, `FaultProxy` | Servers that stall, lie, swap certificates or only speak old protocols; lines that are slow, frozen, cut or refused |
| E2E | `tools/Run-E2E.ps1` | A real host | The real app and engine against a real Windows; see §2a |
| Manual | — | Test matrix below | What can't be automated: real keyboard and mouse, real PSM sessions |

### CyberArk without a tenant
- `tests/RDPManager.Integrations.CyberArk.Tests`: `CyberArkClient` against a simulated CyberArk (`SimulatedCyberArk`,
  built from the request and response shapes in CyberArk's SDK source). Browser sign-in, PIN, a browser that signed in
  someone else, cancel, pod redirect, hosts outside CyberArk, account pages, PSM connect, reason, web-gateway-only,
  token renewal and rotation, sign-out.
- `tests/RDPManager.Desktop.Tests/CyberArkSessionTests`: the app with a fake CyberArk client and the simulated engine.
  Accounts by safe, connect with a ticket and no password, sign-in on demand, reason asked once and used again after a
  lost connection, a refused ticket, an unverified PSM server, errors with their code, sign-out.
- `tests/RDPManager.Desktop.Tests/InfrastructureAccessTests`: the same for the cloud gateway: accounts, library connections and
  folders, files from the portal, lost sessions, refusals.
- `tests/RDPManager.GatewayCheck`: the **real engine** against a gateway that speaks Microsoft's protocol and checks the
  token (`FakeGateway` in the simulator): the token arrives, a refused one ends the attempt, a session starts without
  any password, an unverifiable computer is refused, and no Windows dialog stays. With a computer it opens a session through it. Its test certificate is
  trusted only inside its own process.
  `$env:E2E_PASSWORD = …; RDPManager.GatewayCheck.exe TESTPC tester` (about 10 s; without arguments only the token)

## 2. Test environment
- **Test library:** `tools/New-SampleLibrary.ps1` writes `samples/large` (always the same output): folders up to 16 levels
  deep, one folder with 300 connections, every icon in every colour, very long names, empty folders, and connections that
  fail in different ways. Debug builds always open a copy of it; `package.ps1 -SampleData` adds it to the zip. Change the script, not
  the JSON.

## 2a. End-to-end tests against a real host

```
./tools/Run-E2E.ps1 -TargetHost TESTPC -User tester [-TargetIp 192.168.1.5] [-Scenario full|network|server|stress|exit] [-Reboot] [-NoFullScreen]
```

| Scenario | What it does | Needs |
|---|---|---|
| `full` | Sign-in, resolution, tabs, full screen on one and all monitors, wrong password, unknown and refusing hosts, side by side (resolution per cell, a real click selects the session), its own window and back (stays connected, follows the window), a tab dragged out and carried back with a real mouse (the pointer holds the middle of its title bar, in front of the main window, no new resolution), the full-screen bar with a real click (lies at the very top, stays, and the session keeps the keyboard), full screen from its own window and back, Ctrl+Alt+Del (the security screen has to appear in the session) | A host and an account |
| `network` | The same host through the fault proxy: slow, frozen and cut lines, server away, session taken over | `RDPManager.Simulator` built |
| `server` | Changes the host itself: NLA off, negotiated and legacy security, service restart, silent network, sign-out, Remote Desktop off, with `-Reboot` a restart | `tools/Enable-TestDevice.ps1` run on the host, an administrator account |
| `stress` | Loses and restores one session 60 times | As `network` |
| `exit` | Closes the app while a session is open; the process has to end by itself | As `full` |

The password is asked for (or taken from `$env:E2E_PASSWORD`) and never written to a file. The app gets it through its environment and the scenario types it into the app's own sign-in prompt (the app never stores passwords). Results, logs and screenshots go to `artifacts/e2e/<time>`. The `server` scenario saves the host's settings first and puts them back at the end. `Enable-TestDevice.ps1 -Undo` on the host closes remote control again.

## 3. Manual session test matrix

| Dimension | Values |
|---|---|
| Windows 11 version | 24H2, 25H2 (and whatever is current at release) |
| Scaling | 100%, 150%, 200%; moving a window between monitors with different scaling |
| Monitors | 1, 2 (same DPI), 2 (mixed DPI), 3 |
| Theme | Light, dark |
| Connection type | Direct, via RD Gateway, via CyberArk's gateway, via PSM |
| Events | Resize, minimise/restore, sleep/resume, network drop (disable NIC) → reconnect, remote logoff, remote disconnect, server reboot, wrong password, untrusted certificate, idle timeout |
| Keyboard | Win key, Alt+Tab, Ctrl+Alt+End, app shortcuts while the session has focus, non-US layout |

## 4. Definition of Done (each feature)
- [ ] Code reviewed (self-review checklist when working solo: security rules in SECURITY §3, no `async void`, no empty catch).
- [ ] Unit tests added; `build/build.ps1` green (build, analyzers, tests).
- [ ] No new warnings; packages unchanged or changelog reviewed.
- [ ] The relevant manual matrix rows run, if session or UI behaviour changed.
- [ ] Docs updated.
