# RDPManager guide

**Contents**
1. [Installation](#1-installation)
2. [The window](#2-the-window)
3. [Connections and folders](#3-connections-and-folders)
4. [Inherited settings](#4-inherited-settings)
5. [Search and quick connect](#5-search-and-quick-connect)
6. [Signing in](#6-signing-in)
7. [Working with sessions](#7-working-with-sessions)
8. [Lost and failed connections](#8-lost-and-failed-connections)
9. [CyberArk](#9-cyberark)
10. [Import, export and sample data](#10-import-export-and-sample-data)
11. [Updates](#11-updates)
12. [Keyboard shortcuts](#12-keyboard-shortcuts)
13. [For IT](#13-for-it)

---

## 1. Installation

| | Setup | Zip |
|---|---|---|
| File | `RDPManager-<version>-setup.exe` | `RDPManager-<version>-win-x64.zip` |
| Location | `%LOCALAPPDATA%\Programs\RDPManager` | Any folder |
| Admin rights | No | No |
| Start menu entry | Yes | No |
| Updates | In the app | The app links to the download |

Requirements: Windows 11, x64. .NET is included. Both variants use the same library in your user profile, and uninstalling keeps it.

## 2. The window

<img src="images/main-dark.png" alt="Main window">

| Area | Purpose |
|---|---|
| **Search field**, top left | Filters the tree or connects to a typed host. The button at its end folds the side panel (<kbd>Ctrl</kbd>+<kbd>B</kbd>) |
| **Side panel** | Your connections as a tree; buttons for a new connection and a new folder; *…* for expand, collapse, import and export |
| **Tabs** | One per session. They scroll sideways when they don't fit |
| **Session buttons**, top right | Ctrl+Alt+Del, Reconnect, Disconnect · Side by side, Own window, Full screen |
| **App buttons** | CyberArk and Update (only when they apply), Settings |

Status lights mean the same everywhere:

| Light | Meaning |
|---|---|
| Green | Connected |
| Amber | Connecting or restoring |
| Red | Failed |
| Ring | Tab open, not connected |

The theme follows Windows, or is fixed to dark or light in *Settings › Appearance*.

## 3. Connections and folders

<img align="right" src="images/tree.png" width="260" alt="Sample tree">

**Create:** the buttons above the tree, <kbd>Ctrl</kbd>+<kbd>N</kbd> and <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd>, or the menu of a folder.

**Organise:** drag and drop, also several levels deep. <kbd>F2</kbd> renames in place. *Add to favourites* in the menu of a
connection or search result puts it into *Favourites* at the top of the tree.

**Mark:** a connection has an icon and a colour, a folder a colour. The sample library uses them like this:

| Role | Icon | Colour |
|---|---|---|
| Domain controller | Shield | Blue |
| Database | Database | Purple |
| Application | Apps | Teal |
| File server | Building | Orange |
| Jump host | Lock | Red |
| Production folder | Folder | Red |

**Connect:** double-click or <kbd>Enter</kbd>. *Connect all* on a folder opens everything in it and asks once per account.

<br clear="right">

<img src="images/connection.png" width="620" alt="Connection editor">

| Section | Contents |
|---|---|
| General | Name, host, port, folder, tags, icon, colour |
| Sign-in | User name and domain, or a CyberArk account. Never a password |
| Display | Quality, all monitors, Windows keys, admin session |
| Devices | Clipboard, printers, smart cards, sound, microphone |
| Gateway | Remote Desktop gateway |
| Security | What happens when a server can't prove its identity |

## 4. Inherited settings

A setting that isn't set comes from the level above:

```
Built-in defaults  ›  Settings › Defaults  ›  Folder  ›  Subfolder  ›  Connection
```

<img src="images/folder.png" width="620" alt="Folder settings with inherited values">

The editor shows where each value comes from. Typical uses:

| Set on | Setting | Effect |
|---|---|---|
| Folder *Production* | Server identity: Require | Unverified servers are refused |
| Folder *Azure* | Gateway | All servers below use it |
| Folder *Lab* | Printers: on | Only there |
| One server | Gateway: none | Exception to its folder |

## 5. Search and quick connect

<img align="right" src="images/search.png" width="260" alt="Search results">

<kbd>Ctrl</kbd>+<kbd>K</kbd> puts the cursor into the field. The results replace the tree while you type.

- Finds names, hosts, users, folders and tags.
- <kbd>Enter</kbd> connects, <kbd>Alt</kbd>+<kbd>Enter</kbd> opens the properties, <kbd>Esc</kbd> brings the tree back.
- A right-click opens the menu: connect, show in tree, properties, favourites.
- Opening a result also opens its folders in the tree and selects it there. *Show in tree* does that without connecting.
- A host that isn't in the library is offered as the last result: `server`, `server:3390` or an IP address.

<br clear="right">

## 6. Signing in

<img src="images/sign-in.png" width="420" alt="Sign-in prompt">

1. RDPManager looks up the host and checks its certificate **before** asking the server for anything.
2. An unknown certificate is shown with its fingerprint. *Remember* trusts exactly this certificate for this host; if it
   changes later, you are asked again. Trusted computers are listed in *Settings › Data*.
3. The password is asked for in RDPManager's own prompt. It is kept in memory, encrypted, only while the session is open.

## 7. Working with sessions

<img src="images/side-by-side.png" alt="Side by side">

| Mode | How | Notes |
|---|---|---|
| **Tab** | Default | Drag to reorder |
| **Side by side** | <kbd>Ctrl</kbd>+<kbd>G</kbd> | Every session gets the resolution of its cell. The grey edge marks the active one, which has the keyboard |
| **Own window** | Drag the tab out | Stays connected. Drag it back onto the tabs, or use its dock button. Closing the window ends the session |
| **Full screen** | <kbd>F11</kbd> | Move the pointer to the top edge for the bar. *All monitors* is a display setting |

**Details:** rest the pointer on a tab.

<img src="images/session-card.png" width="340" alt="Session details">

**Windows keys** (<kbd>Win</kbd>, <kbd>Alt</kbd>+<kbd>Tab</kbd>) go to the session by default. The display setting *Windows keys* keeps them on your PC.

**Files** move between your PC and a session by copy and paste. Drives can't be shared.

## 8. Lost and failed connections

- **Lost:** the tab turns amber, and the session is restored as soon as the server answers, also after a restart. Before the
  password is used again, the server has to show the same certificate. *Stop trying* ends it.
- **Failed:** the page names the cause and offers *Reconnect* (<kbd>F5</kbd>) and *Properties*.

| Message | Check |
|---|---|
| Host not found | Name, DNS, VPN |
| Unreachable, Timeout | Server running, Remote Desktop switched on, port, firewall |
| User name or password incorrect, Account locked, Password expired | The account |
| No Remote Desktop permission | Group *Remote Desktop Users* on the server |

The log has the full text and codes: *Settings › Data › Logs*.

## 9. CyberArk

Switch it on in *Settings › CyberArk*. The CyberArk icon appears next to *Settings*; its light is green while signed in.

<img src="images/cyberark.png" width="460" alt="CyberArk panel">

1. **Sign in** opens your browser. The first time, the tenant and your user name are needed.
2. **Choose the account** CyberArk uses for your servers. *Temporary account* lets CyberArk create one for the session, if your
   organisation's policy allows it.
3. **Connect as usual.** Every server in your tree now opens through CyberArk.

| Exception for | Where |
|---|---|
| Everything | *Use for servers* in the panel |
| A folder | *Properties › CyberArk* |
| One server | Right-click › *Connect as*. The server keeps the choice |
| A typed host | The result marked *Direct* |

Technical details: [CYBERARK.md](CYBERARK.md).

## 10. Import, export and sample data

*Settings › Data › Import* or the *…* menu of the side panel.

| Format | Result |
|---|---|
| `.rdp`, one or several | A connection for each |
| `.json` from *Export* | Folders and connections that don't exist yet are added |

*Export* writes plain JSON for another PC or account: names, hosts and user names, never passwords.

**Sample library:** `RDPManager-sample-library.json`, attached to [every release](https://github.com/JoSeRvUs/RDPManager/releases/latest)
([source](../samples/demo/library.json)). 225 made-up servers in 35 folders:

| Folder | Shows |
|---|---|
| Sites | Site › environment › role, colours by risk, stricter security in *Production* |
| Cloud | Gateways inherited by all servers of a provider |
| End-user computing | Personal desktops and admin workstations |
| Customers | One folder per customer, each with its own domain |
| Lab | Looser defaults, other ports |

To remove it again, delete those folders.

## 11. Updates

<img src="images/update.png" width="440" alt="Update panel">

RDPManager asks GitHub once a day for a newer version. If there is one, a download icon appears next to *Settings*, and the same
panel is in *Settings › About*.

1. **Update** downloads the setup in the background. The light on the icon is amber meanwhile, then green.
2. **Restart** closes RDPManager, installs the update and starts it again. Open sessions are asked about first.

The setup is only started if its size and SHA-256 checksum are those published by GitHub. *Settings › About › Check daily* switches
the check off. The zip variant opens the release page instead.

## 12. Keyboard shortcuts

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>K</kbd> | Search or connect |
| <kbd>Ctrl</kbd>+<kbd>N</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd> | New connection / folder |
| <kbd>Enter</kbd> | Connect |
| <kbd>F2</kbd> / <kbd>Delete</kbd> | Rename / delete |
| <kbd>←</kbd> / <kbd>→</kbd> | Collapse / expand folder |
| <kbd>Ctrl</kbd>+<kbd>Tab</kbd> | Next tab |
| <kbd>Ctrl</kbd>+<kbd>W</kbd> | Close tab |
| <kbd>F5</kbd> | Reconnect |
| <kbd>F11</kbd> | Full screen |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Break</kbd> | Leave full screen |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>End</kbd> | Ctrl+Alt+Del in the session |
| <kbd>Ctrl</kbd>+<kbd>G</kbd> | Side by side |
| <kbd>Ctrl</kbd>+<kbd>B</kbd> | Side panel |

## 13. For IT

| Topic | Details |
|---|---|
| Silent install | `RDPManager-<version>-setup.exe /VERYSILENT /NORESTART`, in the user's context |
| Silent uninstall | `%LOCALAPPDATA%\Programs\RDPManager\unins000.exe /VERYSILENT` |
| Data | `%APPDATA%\RDPManager\v2`: library, settings, five backups each, encrypted for the user |
| Logs, update files | `%LOCALAPPDATA%\RDPManager`: 14 days of logs, no secrets |
| Other data folder | Environment variable `RDPMANAGER_DATA_DIR` |
| Network | RDP to the servers or gateways; `api.github.com` and GitHub's download hosts for updates; CyberArk's hosts if used |
| CyberArk presets | Registry policy, see [CYBERARK.md](CYBERARK.md#2-configuration) |
