# Release notes

## 1.0.1

- Right-click menu for search results: connect, show in tree, properties, favourites.
- Opening a search result also opens its folders in the tree and selects it.

## 1.0.0

The first public release.

### Sessions
- Embedded Remote Desktop sessions as tabs, side by side, in their own windows or in full screen, changed without reconnecting.
- The remote resolution follows the window, the cell or the monitor.
- Session details on every tab: address, latency, bandwidth, resolution, sign-in protection, certificate.
- Lost sessions are restored automatically, also after a server restart.

### Library
- Folder tree with inherited settings, favourites, icons, colours and tags.
- One field to search or connect.
- Import of `.rdp` files and libraries, export of the library.

### Security
- Passwords are never saved. Library, settings and backups are encrypted for the Windows account.
- The server's identity is checked before the sign-in. Network Level Authentication is enforced where available.
- Local drives are never shared.

### CyberArk (optional)
- Sign-in in the browser with SSO and MFA.
- Own servers through Secure Infrastructure Access or PSM, with vaulted accounts and a token for every connection.

### Updates
- Daily check, download and installation from within the app, verified by checksum.

### Known limitations
- The setup is not code-signed: Windows SmartScreen may ask before the first start.
- Windows 11 on x64 only.
- *All monitors* is one desktop across all monitors, not one per monitor.
