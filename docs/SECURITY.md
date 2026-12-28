# Security

Report a vulnerability privately: *Security › Report a vulnerability* on the GitHub page, not as an issue.

## 1. Assets
- Passwords typed into the app's sign-in prompt (in memory only, while their session is open; never stored).
- CyberArk platform tokens (in memory).
- CyberArk gateway tokens, PSM one-time tickets and .rdp contents (in memory only).
- The connection library: hostnames, usernames and network structure. This is sensitive for reconnaissance.
- The integrity of the app binaries and their dependencies.

## 2. Threats and controls (STRIDE summary)

| Threat | Example | Control |
|---|---|---|
| **Spoofing** of an RDP server | MITM collects credentials | The app checks the certificate **before** connecting and asks in its own dialog; "Remember certificate" pins host + SHA-256, and a changed certificate is asked about again. Where the server supports it, NLA is **enforced without negotiation**, so a machine that takes over after the check can't talk the client down to plain TLS and collect the password. A computer that shows no certificate (legacy security) is refused by the app and never reaches the engine. Only behind an RD Gateway, where the app can't look, the engine refuses unverified servers (authentication level **1**). A restored session needs the same certificate. Restricted Admin / Remote Credential Guard options |
| **Spoofing** of a CyberArk sign-in | Phishing-style embedded login; a sign-in started by someone else and completed by the user (device-code style) | System browser only (RFC 8252); sign-in starts only when the user asks; the token must name the user who signed in; the PIN step when the tenant turns it on; requests only to the tenant's CyberArk hosts over HTTPS (platform discovery, `*.id.cyberark.cloud`, `<tenant>.privilegecloud.cyberark.cloud`), redirects not followed; OS certificate validation, no bypass anywhere; no password is ever asked for |
| **Tampering** with data files | Malware edits `library.json` to point a server entry at an attacker's host | Accepted risk: the file is in the user profile and the same user could do anything anyway. Mitigated by certificate validation (above) and by encryption: a file that doesn't decrypt is quarantined |
| **Tampering** with `.rdp` files | A file sent by somebody else points to another server or gateway, or shares the local drives | The app asks first and names the computer and the gateway; a file can only reduce what is shared; passwords in it are ignored; it can't weaken the identity check |
| **Token theft** through a CyberArk connection file | A sent file, or a manipulated answer, names a foreign gateway that would receive the token | Only `<name>.rdp.cyberark.cloud` is accepted for server and gateway; tokens go only to CyberArk hosts of the own tenant; the engine verifies the gateway's certificate; tokens are never logged or stored |
| **Tampering** with binaries | Swapped DLLs | Installed under LocalAppData with default ACLs; pinned packages + lock files; releases built and attested by GitHub Actions; updates only from the project's own releases, verified by SHA-256 before they start |
| **Repudiation** | Who opened which privileged session? | PSM recording + per-user tokens (CyberArk side); local structured log of session events |
| **Information disclosure** | The library (host names, user names, network structure) copied off a PC or a backup | `library.json`, `settings.json` and their backups are encrypted for the Windows user (DPAPI); no password is stored anywhere. Exports are plain JSON on purpose, and the app says so |
| **Information disclosure** | Passwords or tokens in logs, exports, crash dumps | Tested: logs and exports contain none; exports never contain secrets; tokens in memory only; `PreparedConnection` secrets zeroed after handoff; no telemetry. The sign-in of an open session is kept in memory, encrypted with a key only the process has (`ProtectedSecret`, CryptProtectMemory), to restore it after a network loss; it is wiped when the session ends |
| **Information disclosure** | Device redirection leaks local drives to the remote | Drives are **never** shared (no option; the engine always gets it off). Printers, USB, PnP and cameras **off** by default; clipboard on but switchable per folder |
| **Denial of service** | RDP control crash kills all sessions | Accepted: sessions run in-process (ARCHITECTURE §7); tabs come back at the next start |
| **Elevation of privilege** | — | App runs `asInvoker`; no services, no network listeners |

## 3. Rules for code
1. Never write a secret to a log, file, exception message, or `ToString()`. Secret-holding types override `ToString()` to return `***`.
2. No `catch {}`. Catch specific exceptions, then log and surface them.
3. No certificate-validation bypass (`ServerCertificateCustomValidationCallback` returning true, and similar).
4. Build JSON and protocols with serializers, never with string interpolation.
5. Every HTTP call has a timeout, cancellation and error mapping.
6. Do not enable MsRdpEx's `ClearTextPassword` / `GatewayPassword` .rdp options; they are test-only. Pass secrets through the control's API.

## 4. Third-party components
| Component | Licence | Notes |
|---|---|---|
| Avalonia 12 | MIT | UI framework |
| Devolutions.MsRdpEx | MIT | Uses API hooking (Detours) inside its own process; some endpoint protection may flag that |
| CommunityToolkit.Mvvm | MIT | |
| Serilog | Apache-2.0 | |

Process: exact versions in `Directory.Packages.props`, `packages.lock.json` committed, `NuGetAudit` on (the build fails on high or critical advisories), and upgrades done deliberately with a changelog review.

## 5. Distribution
- The setup is not code-signed yet, so Windows shows SmartScreen and Smart App Control warnings.
- Every release lists SHA-256 checksums (`SHA256SUMS.txt`) and has a build attestation:
  `gh attestation verify RDPManager-<version>-setup.exe --repo JoSeRvUs/RDPManager`.
