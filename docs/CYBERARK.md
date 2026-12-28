# CyberArk integration

How RDPManager signs in to CyberArk and opens sessions through it. For everyday use, see the [guide](GUIDE.md#9-cyberark).

**Requirements:** CyberArk Identity with single sign-on in the browser, Privilege Cloud, and one of:
- **Secure Infrastructure Access (SIA)**, CyberArk's cloud gateway: the default.
- **PSM** servers in the organisation's network.

**State:** proven with a real tenant: sign-in with PIN, the account list, sessions through SIA with a vaulted domain account.
Tested against a simulated CyberArk only: PSM, temporary accounts.

RDPManager is not affiliated with CyberArk.

## 1. Role in the app

- CyberArk is an **optional connection provider**. Settings › CyberArk switches it on or off; until the user
  decides, it is on when a tenant is known (typed before, or set by IT). Switched off, the user is signed out and nothing
  of it is shown.
- It contributes:
  1. A sign-in state (the mark next to Settings in the title bar; its light is green signed in, amber busy, an empty ring signed out).
  2. The user's own servers, connected and signed in through CyberArk (§5).
  3. Only with PSM: a "CyberArk" root in the tree with the accounts (§4).
- What is stored locally: tenant and user name, and for a library connection the account's number, name and domain. Never a
  token or a password.

## 2. Configuration

**For users:** Settings › CyberArk › Enabled, then the CyberArk mark next to Settings. The first time, the tenant
and the user name; afterwards one click, and the browser does the rest. When the sign-in has ended, connecting signs in
first.

**Your servers through CyberArk:** after the first sign-in the app asks once with which account CyberArk signs in to the
servers of the tree (and the name of their network, if the company uses such names). From then on every server, also a host
typed in the search box, goes through CyberArk.
- **For all servers:** the CyberArk mark in the title bar opens a panel with the switch "Use for servers" and the
  accounts. Switched off, everything connects directly and the account is remembered; this works signed out, too.
- **For one server:** right-click › Connect as: the default, the accounts for this server, a temporary account, or a direct connection. It
  connects at once, and the server keeps the choice; the tree shows it behind the name.
- **For a folder:** Properties › CyberArk (account and network). A typed host has two results, "CyberArk" and "Direct".

**A file from CyberArk's portal:** opening it connects with the token in it, without a sign-in. Importing it (Settings ›
Data) makes a connection of the library and, the first time, fills in the tenant and user. The token is not
kept: every later connect gets a fresh one.

**For IT** (so users type only their name): registry policy `HKLM\SOFTWARE\Policies\RDPManager` (or HKCU), string
values `CyberArkTenant` (for example `contoso`), `CyberArkConnectionComponent` (default `PSM-RDP`) and, only if
discovery can't find it, `CyberArkIdentityUrl`. `CyberArkRoute` is `SIA` (default) or `PSM` and locks the setting.

| Setting | Example | Source |
|---|---|---|
| Tenant subdomain | `contoso` | User setting or machine policy |
| Identity URL | `https://<tenant-id>.id.cyberark.cloud` | Discovered from the subdomain (platform discovery) or configured |
| Secure Infrastructure Access API | `https://<subdomain>.dpa.cyberark.cloud/api/` | Derived |
| Route | Secure Infrastructure Access, or PSM | Policy/setting |
| Privilege Cloud API | `https://<subdomain>.privilegecloud.cyberark.cloud/PasswordVault/API/` | Derived |
| Default connection component | `PSM-RDP` | Policy/setting, overridable per account |

## 3. Sign-in

### Identity API with browser sign-in
The user signs in **in the system browser**, against the company's identity provider, with whatever MFA CyberArk
and the IdP require. The app never sees a password. CyberArk's own tools do it this way: the browser does not
redirect back to the app. The app waits for CyberArk to confirm the sign-in, and the token goes to the app's own
sign-in session; it never passes through the browser.

1. **Start, only when the user asks** (Sign in button). `POST {identity}/Security/StartAuthentication` with
   `{ User, Version: "1.0", PlatformTokenResponse: true, MfaRequestor: "DeviceAgent" }`. If the response names a
   `PodFqdn`, repeat it there, but only if that host is under `*.id.cyberark.cloud` or the configured tenant.
2. **Browser:** the response holds `IdpRedirectShortUrl` and `IdpLoginSessionId`. Open the short URL in the **system
   browser** (never an embedded web view: RFC 8252; the browser carries SSO, Windows Hello and device compliance).
   Show "Complete sign-in in your browser…" with the user name, the tenant and Cancel.
3. **Wait:** `POST /Security/OobAuthStatus` with `{ SessionId: IdpLoginSessionId }` once a second, until `Success`
   with a token, Cancel, or 5 minutes (CyberArk's own limit).
4. **PIN:** if the response sets `IdpOobAuthPinRequired`, the browser shows a PIN; the user types it into the app,
   which sends it with `AdvanceAuthentication` (mechanism `OOBAUTHPIN`). This step stops someone else's started
   sign-in being completed by the user (the same trick as device-code phishing). Administrators should turn it on.
5. **No password in the app:** if CyberArk offers only a password mechanism (`UP`), the app does not ask for it. It
   says the account has to sign in through SSO and to contact the CyberArk admins. CyberArk's own MFA happens in the
   browser too; the app has no mechanism of its own (no push, no codes).
6. **Check:** the user claim in the token (`unique_name` / `sub`) must match the name the user entered.
7. The **platform token** (a JWT) goes as `Authorization: Bearer` to the Privilege Cloud API, and only to the
   configured tenant's hosts.
8. **Refresh:** `POST /OAuth2/RefreshPlatformToken` (cookies `refreshToken-<tenant>` and `idToken-<tenant>`, which
   rotate) about 2 minutes before `exp`. If it fails, the user signs in again; with SSO that is one click.

### Token handling
- Tokens and refresh cookies are kept **in memory only**, in one cookie container per sign-in. Nothing goes to disk.
  Sign-in happens once per app start; SSO usually makes this a single click.
- Tokens are bearer tokens (CyberArk shows no sign of DPoP or certificate-bound tokens), so the protection is memory
  only, short life, rotation, the user check and the host allow-list.
- TLS uses the default .NET certificate checks, with no custom callback; company proxies work through the Windows
  trust store.
- **Sign-out and exit:** call `/Security/logout`, then drop the tokens, cookies and any .rdp buffers.
- Logged: tenant, user name, account ID, connection component, HTTP status, CyberArk error code and correlation ID,
  timings. **Never** logged: tokens, cookies, `IdpRedirectShortUrl`, `IdpLoginSessionId`, PINs, .rdp contents.

## 4. Browsing accounts
- `GET /API/Accounts?search=<text>&searchType=contains&offset=<n>&limit=100`, optionally with `filter=safeName eq <safe>`.
- Display fields: name, address, userName, safeName, platformId, and `remoteMachinesAccess`.
- **Paging:** the app pages through results using `offset` and `limit`. Search runs on the server, with a 300 ms delay after the last keystroke.
- Results are cached in memory per sign-in session; the user can refresh manually.
- **Which accounts are offered:** for all servers those of a domain; for one server also those of this computer and those whose
  `remoteMachinesAccess.remoteMachines` ("srv1;srv2") names it. An account with `accessRestrictedToRemoteMachines` is offered
  for its computers only.
- **In the tree** CyberArk adds nothing: people work with their own servers. Only with PSM, where the accounts are what can be
  connected to, they have their own root.
- **Accounts of a domain:** the vault doesn't say which kind an account is. A platform with "domain", "LDAP" or the part "DOM"
  or "AD" in its name counts as one (`WinDomain`). When connecting nothing is guessed: if the
  account's address is another one than the computer's, it is sent as the domain.
- **The portal's own target list** ("Infrastructure", "Add target") has no documented API, and the documented ones
  (`targetsets`, `access-policies`) answer 403 to ordinary users. So the servers come from the user's own tree.
- **Connection components:** there is no documented end-user API that lists the allowed components per account. Use the configured default (`PSM-RDP`); on error, offer the alternatives (for example `PSM-RDP-Console`) from configuration.

## 5. Secure Infrastructure Access

The way of the portal's "download .rdp file", without the portal and the file.

**1. Ask for access**, at the moment of connecting, with the same browser sign-in as Privilege Cloud (§3):

```
POST https://<subdomain>.dpa.cyberark.cloud/api/adb/sso/acquire
Authorization: Bearer <platform token>
{ "token_type": "rdp_file", "service": "DPA-RDP", "token_response_format": "extended",
  "token_parameters": { "targetAddress": "app01.contoso.com", "targetDomain": "contoso.com",
                        "targetUser": "adm-berg", "vaultedAccountID": "12_9" } }
→ 201 { "token": { "text": "<the .rdp file>" }, "metadata": { "created_at": …, "expires_at": … } }
```

- `vaultedAccountID` is the account's number in Privilege Cloud (§4). It needs `targetUser`. Without both, CyberArk makes a
  temporary account on the computer ("Temporary account" in the app, zero standing privileges).
- The file's user name tells the gateway what to do: `secureaccess /i <user> /s <tenant> /d <domain> /a <computer>
  /n <network> /u <account> /v <account number>`. The portal's download has the network name (`/n`), the API's file doesn't
 ; the app adds the one that is set, and the gateway takes it.
- The answer's `metadata`: the token is valid for **60 seconds**, for **one** use, from the same public address.
  So it is asked for at the moment of connecting, and every reconnect asks for a new one.
- `gatewayaccesstoken` is the constant `secureaccess`; the secret is in `alternate shell` (` /sso <token> /sso_type rdp_file`,
  with a space in front, passed on unchanged).
- A short computer name is accepted by the API like a full one.

**2. Check the file.** Both `full address` and `gatewayhostname` must be `<name>.rdp.cyberark.cloud`; anything else is
refused, because it would receive the user's token. The same check decides whether a file someone opens is CyberArk's.

**3. Connect** with the embedded engine at once. Windows documents only the .rdp names of the token, not how a program
hands it to the control. Found by watching what the engine itself decrypts (Windows 11 26100), and checked with
`tests/RDPManager.GatewayCheck`:

| .rdp key | Embedded control setting |
|---|---|
| `gatewayhostname` | `TransportSettings.GatewayHostname`, always used |
| `gatewaycredentialssource:i:5` | `TransportSettings.GatewayCredsSource = 5`, `TransportSettings3.GatewayCredSourceCookie = 1` |
| `gatewayaccesstoken` | `GatewayEncryptedAuthCookie` = Base64 of `CryptProtectData`(token as UTF-16); `GatewayEncryptedAuthCookieSize` = length of that text |
| `username`, `alternate shell` (`/sso …`) | `UserName`, `SecuredSettings.StartProgram` |
| `enablecredsspsupport` | as the file says; no password exists here |

- Sharing (clipboard, printers, …), display and performance come from the app's own settings.
- The certificates of the gateway and of the computer behind it are checked by Windows, as the portal's file demands
  (`authentication level:i:1`). The app asks nothing: unverified ones are refused, and the warning Windows would leave on
  the screen is closed at once.
- No password exists, so a computer that insists on NLA behind the gateway can't be entered; the session's page says so
  (engine code 7943).
- **A lost session** gets a fresh token for the same account, whatever was switched meanwhile, and comes back without a question while the sign-in lasts. If CyberArk can't be
  reached, it waits and tries again like any other session.
- **Several sessions** at once through the same gateway don't affect each other, also when one is closed (checked).
- **A refused token** (expired, or no policy) ends in one sentence on the session's page, never in a password prompt.
- A computer in the library stays an ordinary connection while CyberArk is switched off or the route is PSM.

Not used: CyberArk's MFA-caching token (one token for many connections; the app's own sign-in does that job) and
just-in-time elevation (`/e`).

## 6. PSM connect

**Request:**

```
POST /API/Accounts/{accountId}/PSMConnect
Accept: application/octet-stream
{ "ConnectionComponent": "PSM-RDP", "reason": "...", "TicketingSystemName": "...", "TicketId": "..." }
→ 200: .rdp file contents (one-time ticket, valid for seconds)
```

`PSMConnect` is still CyberArk's current documented API. The ticket is reported to be valid for only about 6
seconds and is spent once the session starts. CyberArk says users may connect "with any standard RDP client, such
as MSTSC or a connection manager", so embedding the engine is allowed. The ticket needs **CredSSP (NLA) off**
(`EnableCredSspSupport:i:0`), and the engine has to run the alternate shell.

**Handling:**
- Call it **only at the moment of connecting**, never ahead of time.
- Parse the .rdp text **in memory** (`PsmConnection`); unknown keys are ignored.
- Map it to the embedded control and call `Connect()` immediately. Then zero the buffers.

| .rdp key | Embedded control setting |
|---|---|
| `full address` | `Server` (the PSM server) |
| `server port` | `AdvancedSettings.RDPPort` |
| `username` (`PSM@<guid>`) | `UserName` |
| `alternate shell` (`PSM@<guid>`) | `SecuredSettings.StartProgram` |
| `EnableCredSspSupport` | `AdvancedSettings.EnableCredSspSupport` |
| `authentication level` | `AdvancedSettings.AuthenticationLevel` |
| display and redirection keys | Mapped, **then constrained**: a redirection that CyberArk disabled is never enabled |

- **Reconnect** always calls `PSMConnect` again, because tickets are one-time. A reason the user already entered is reused within the same session.
- There is no fallback through `mstsc.exe`: it would write the ticket to disk, and Windows warns about unsigned files.

## 7. Access workflows
- **Reason required:** asked for once per tab and sent with the request.
- **Dual control, ticketing systems:** not supported yet; request access in CyberArk's portal.
- **Errors** name the cause with CyberArk's error code.

## 8. Network prerequisites
- Client → Identity and Privilege Cloud over HTTPS on 443.
- **Secure Infrastructure Access:** client → `<subdomain>.dpa.cyberark.cloud` and `<subdomain>.rdp.cyberark.cloud`, both on 443. The
  computers themselves need not be reachable.
- **PSM only:** client → **PSM servers** on TCP 3389 (or the configured port). These servers are customer-hosted.

## 9. Audit and security
- Every API call uses the **user's own token**, never a shared service account. This keeps PSM recordings and reasons attributed to the real user.
- No passwords are ever retrieved; the client never sees account secrets.
- Tokens, tickets and .rdp contents are never written to disk by the app.
- Logged: account ID, component, CyberArk correlation ID, outcome. Never logged: tokens, tickets, .rdp contents.
