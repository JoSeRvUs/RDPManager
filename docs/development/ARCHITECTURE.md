# Architecture

## 1. Solution layout and dependency rules

```
                 ┌──────────────────────┐
                 │  RDPManager.Desktop  │  Avalonia shell, views, view models,
                 │   (WinExe)           │  composition root, app services 
                 └───┬──────┬──────┬────┘
                     │      │      │
        ┌────────────┘      │      └───────────────┐
        ▼                   ▼                      ▼
┌───────────────┐  ┌────────────────┐  ┌──────────────────────────────┐
│ RDPManager.   │  │ RDPManager.Rdp │  │ RDPManager.Integrations.     │
│ Storage       │  │ (MsRdpEx)      │  │ CyberArk                     │
└──────┬────────┘  └───────┬────────┘  └──────────────┬───────────────┘
       │                   │                          │
       └───────────────────┼──────────────────────────┘
                           ▼
                 ┌──────────────────────┐
                 │   RDPManager.Core    │  domain model, contracts, state machine,
                 │   (no UI, no COM)    │  policies; pure C#, fully unit-testable
                 └──────────────────────┘
```

Rules:

- **Core** references nothing else in the solution. It has no Avalonia, COM or HTTP dependencies, and no P/Invoke.
- **Storage**, **Rdp** and **Integrations.\*** reference only Core. None of them references another of the three.
- **Desktop** is the only project that knows about all of them; `App.axaml.cs` wires them together.

## 2. Core concepts

| Concept | Description |
|---|---|
| `ConnectionEntry` | Something you can connect to: id, name, host, port, folder, tags, favourite flag, icon/colour, credential reference, and **settings overrides**. |
| `Folder` | A tree node identified by **Id**, with ParentId, name, colour and settings overrides. Renaming never breaks a reference. |
| `ConnectionSettings` | Display, redirection, gateway, performance and security options. Every field is nullable: `null` means *inherit*. |
| Settings inheritance | The effective settings are: app defaults ← parent folders (top down) ← the connection's own overrides. The editor shows where each value comes from. |
| `CredentialRef` | Either `Prompt` (the app's own sign-in prompt; the password is never stored) or `ProviderManaged` (CyberArk signs in). |
| `PreparedConnection` | Everything the session engine needs **right now**: target, port, username/domain, a secret handle, a gateway token or a PSM start program, and the effective settings. It is short-lived and its secrets are zeroed after use. |
| `ISessionHost` | Abstraction over one RDP control instance: Connect, Disconnect, Resize, events. Implemented in `RDPManager.Rdp` on MsRdpEx. Tests use a fake. |
| `Session` | Tab-level state, driven by the **session state machine** (§4). |

## 3. Connection flow

```
User picks entry ──► Provider.PrepareAsync(entry)
                       Local:    resolve effective settings + ask for the password in the app's own prompt
                       CyberArk: ensure signed in → ask for a token (SIA) or ticket (PSM) → read the .rdp in memory
                     ──► SessionStateMachine: Preparing → Connecting
                     ──► ISessionHost.Connect(prepared)   (secret handed to the control, then zeroed)
                     ──► events → state machine → view model → tab UI
```

On reconnect, the flow goes **back through `PrepareAsync`**. That matters because CyberArk's tokens and tickets are short-lived. The password typed for a session is kept in memory, encrypted, only while the session is open (restoring a lost session, F5); after a disconnect it is asked again. Addresses are looked up again, too.

## 4. Session state machine

```mermaid
stateDiagram-v2
    [*] --> Preparing
    Preparing --> Connecting: prepared
    Preparing --> Failed: provider error / user cancelled
    Connecting --> Connected: OnLoginComplete
    Connecting --> Failed: timeout / permanent error
    Connecting --> Disconnected: OnDisconnected
    Connected --> Disconnected: OnDisconnected
    Connected --> Closing: user closes tab / idle timeout
    Connected --> Reconnecting: classified Lost and attempts < max
    Disconnected --> Closed: classified Ended
    Disconnected --> Failed: could not be restored
    Reconnecting --> Connected: signed in again
    Reconnecting --> Failed: too many attempts / other identity / sign-in refused
    Reconnecting --> Disconnected: user stops trying
    Failed --> Preparing: user clicks Reconnect
    Closing --> Closed
    Closed --> [*]
```

**Disconnect classification** lives in `RDPManager.Rdp` as a pure function with a table-driven unit test. It maps `(discReason, extendedReason)` to `Ended | SignInRefused | Lost`. The text for the user comes from Windows.

- Codes 1 (local), 2 (remote by user), 3 (remote by server) and the logoff extended reasons count as **Ended**.
- A disconnect **we** started (closing a tab, idle timeout, connect timeout) is flagged in the state machine before calling `Disconnect()`. It is never reconnected, whatever code comes back.

**Restoring a lost session** (`MainViewModel.RestoreSessionAsync`) is the app's job; the engine's own automatic reconnect is switched off with its documented property (`EnableAutoReconnect`). Reasons (measured 2026-12-15):

- The engine draws its own old-style "Reconnecting" box inside the session and doesn't tell the app, so tab and library keep saying Connected. Its documented event (`OnAutoReconnecting`) never arrived.
- It gives up after about 30 s, which is too early for a server that restarts, and it doesn't check again whom it talks to.
- It needed 10 s for a cut line; the app needs 2 s.

If a later Windows version delivers the event, the native way becomes the better choice again: less code, and no password kept in memory.

How it works:

- It starts when a **signed-in** session is Lost: nobody ended it on purpose and the sign-in wasn't refused. Codes nobody knows count as lost, so there is no list to maintain. Losing the line while still connecting is an ordinary failure.
- The tab keeps its engine, which connects again (a new one per attempt leaves threads and handles behind). Everything else starts from scratch: look up the address (it may have changed), check the certificate, sign in.
- Nothing is asked. The computer must show the same certificate as before, or one that Windows trusts. Anything else ends the attempt **before** the password is sent.
- A computer that doesn't answer is waited for without using the engine. The pause grows by a second each time, up to 5 s, for 20 attempts. A session that breaks again within 30 s keeps counting, so a flapping line can't loop forever.
- "Stop trying" keeps the tab and shows Disconnected.

### Native features we replace

Rule: everything users see and control around a session is the app's own; the engine renders and transports it. A custom version is built only when it does the **whole** job, through a documented setting. A setting that only repeats the default is not set. Every entry here has an E2E test, so a Windows update that changes something is noticed.

| Native feature | What the app does instead | Why | How it is switched off |
|---|---|---|---|
| Certificate warning | Checks the certificate before connecting, asks in its own dialog, remembers decisions | The password must not be sent first; Windows' dialog blocks the app | `AuthenticationLevel`, after the app's own check |
| Security negotiation | NLA at once, when the server supports it | Nobody can step in after the check | `NegotiateSecurityLayer` |
| Sign-in prompt | Own prompt; user names are kept, passwords never | One place for credentials, nothing stored | `AllowPromptingForCredentials` |
| Full screen and its bar | Own full screen, its bar like a session window's title bar | Sessions stay reachable, one design | `ContainerHandledFullScreen`, `DisableConnectionBar` |
| Automatic reconnect | See "Restoring a lost session" | Visible in the app, waits for restarts | `EnableAutoReconnect` |
| Ctrl+Alt+Del | Tab menu and full-screen bar | An embedded session has no menu for it | all six keys in one `SendKeys` call on the generated interface (the MSTSCLib wrapper takes one key a call, which Windows ignores) |
| Several sessions at once | Side by side in the main window (`SessionLayoutPanel`), each at its cell's resolution | Watch and work on several computers without windows piling up | Nothing to switch off: each session's view only gets a smaller cell |
| A session in its own window | `SessionWindow`: the session and a 36px bar, nothing else | Put a session on another monitor next to the main window | The engine's window is moved, not re-created (see below) |
| Windows shortcuts | Inheritable "Windows keys" setting: session or this PC | Per folder or connection | `KeyboardHookMode`, `keyboardhook` |

**Side by side.** The same session views are arranged in a grid instead of stacked, so switching never re-creates a
session. A click into a session goes to the engine's window, which belongs to the engine's input thread and never
reaches the app as a pointer event. While sessions are side by side, a mouse hook on each thread that owns a window
inside the app's window (`WH_MOUSE` per thread, never system-wide) passes the position of a button press to the UI
thread, which selects the session under it. Status pages are the app's own content and select on click directly.

**A session in its own window** (tab menu "Move to new window"). Like a tab dragged out of a browser, but with one rule:
the main window is the only one with the whole app (library, search, tabs, settings, side by side). A session
window has the session and what acts on that session only (Ctrl+Alt+Del, Reconnect, Disconnect, back to the main
window, the window buttons); it never opens, lists or controls other sessions. Closing it ends its session, as closing
the tab would.
- `MainViewModel.Sessions` holds every open session; `Tabs` only those in the main window. Connecting, restoring and
  closing work on `Sessions`; the tab strip, side by side, tab switching and "Close other tabs" on `Tabs`.
- Dragging (`MainWindow.TabDrag`) is one state machine: the main window has the mouse from the press to the release and
  decides on every move whether the session is a tab (at which place) or a window (where). A session window moved by its
  title bar is moved by Windows; over the tabs that move is ended and the main window takes the mouse.
- `Docked` has the same sessions as `Tabs` in the order they arrived. The session area shows `Docked` and only its cells
  follow the tab order, so moving a tab never takes an engine's window out and puts it back.
- The own window opens at exactly the size the session has, so the server doesn't change its resolution; only when that
  would nearly fill the screen it opens smaller. A size the user chose is kept for the next time.
- Moving: the session leaves `Tabs` (its view leaves the main window) and its window is shown in the same UI step. The
  engine's view tears its session down only when Avalonia destroys its native window, which Avalonia delays to the end
  of the step, so the view is re-parented instead. Back to the main window works the same way in reverse.
- The window opens at the size the session already has, so the remote resolution doesn't change; then it follows the
  window. Connecting to that connection again from the main window brings its window to the front.
- Tested on a real host: the session stays signed in (its "connected for" time runs on), follows the window's size,
  and comes back as a tab.

Everything else is Windows' own: the protocol, drawing, clipboard (including copying files), devices, time-outs, network tuning, error texts.

## 5. Storage

```
%AppData%\RDPManager\v2\
  library.json        { schemaVersion: 2, folders[], connections[] }       encrypted (DPAPI, current user)
  settings.json       { schemaVersion, theme, defaults, open tabs, ... }    encrypted (DPAPI, current user)
  backups\            last 5 versions of each file, encrypted
%LocalAppData%\RDPManager\logs\
```

No password is stored anywhere.

- **Write path:** serialize, write `*.tmp`, then `File.Replace(tmp, target, backup)`. All writes go through one serialized writer queue, so there are no concurrent writers.
- **Read failure:** quarantine the file, start with an empty in-memory library, mark storage **read-only**, and show a banner offering to restore from a backup.
- **Single owner:** one `LibraryStore` holds the in-memory state, and view models observe it.
- **Migrations:** `schemaVersion` n → n+1 migrators work on the JSON before it is read (`LibraryMigration`) and are unit tested with fixtures. 1 → 2 removes saved passwords and keeps the user names.
- **Encryption:** `DocumentFormat.Encrypted` (`UserDataProtection`, DPAPI). Plain files of older versions are read and written back encrypted.
- **Import:** exported libraries and `.rdp` files.

## 6. Configuration and policy

- **User settings:** `settings.json`.
- **IT policy (registry, Group Policy or Intune):** `HKLM\SOFTWARE\Policies\RDPManager` (or the same under HKCU),
  string values `CyberArkTenant`, `CyberArkIdentityUrl`, `CyberArkRoute`, `CyberArkConnectionComponent`. A set value wins over the user's
  setting and is shown read-only. There is no policy file and no other locked setting.

## 7. Process model

- **One app per Windows user and data folder** (`SingleInstance`), so two windows never write the same library. A
  later start (Start menu, a double-clicked `.rdp` file) hands its file to the running app through a named pipe only
  the same user can open (`CurrentUserOnly`), lets it come to the front, and ends. The running app only accepts a
  full path to a `.rdp` file, and asks before connecting as for any file. If it doesn't answer within 2 s (it is
  closing), the new start goes on by itself.

- Sessions run in-process, one engine view per tab. Inactive tabs keep their session alive but hidden. `ISessionHost` is the seam
  for moving sessions into processes of their own, should that become necessary.

## 8. Cross-cutting concerns

- **Logging:**
  - Serilog, one file a day in `%LocalAppData%\RDPManager\logs`, kept for 14 days, at most 20 MB each.
  - Secrets, tokens and .rdp contents are never logged.
- **Errors:** no `async void` except UI event handlers. Those wrap their work in a helper that logs and shows the error.
- **Threading:**
  - The RDP control and the UI run on the UI thread.
  - Storage and HTTP are asynchronous.
  - View models never block (no `.Result` or `.GetAwaiter().GetResult()`).
- **Updates** (`UpdateCheck`, `UpdateInstaller`):
  - The repository is set at build time. The app asks GitHub for its releases once a day.
  - Only a setup of that very release, with a SHA-256 digest from GitHub's API, is offered for installation; otherwise the release page.
  - The checksum is verified after the download and again, with the file held open, when the setup is started. The setup waits for
    the app's process to end, replaces the files and starts the app again.
- **Packages:**
  - Central package management (`Directory.Packages.props`) with exact pinned versions.
  - Lock files (`packages.lock.json`).
  - Restores run with the vulnerability audit enabled.
