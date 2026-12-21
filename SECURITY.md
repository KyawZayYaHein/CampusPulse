# Security Policy

Campus Pulse is a **local-first** academic monitoring tool. Student credentials and academic data are never sent to any third-party server or cloud database.

## How Credentials Are Protected
- Moodle tokens and optional auto-relogin credentials are encrypted locally using **Windows DPAPI** (`DataProtectionScope.CurrentUser`).
- Credentials are transmitted **only** directly over HTTPS to your configured university Moodle server (default: `https://lms.miit.edu.mm`).
- Captive portal redirects are checked before sending authentication requests.
- Transient plaintext password buffers are wiped from memory with `CryptographicOperations.ZeroMemory` after encryption.

## Supported Versions
| Version | Supported |
| :--- | :---: |
| `0.1.x` | Yes |

## Reporting a Vulnerability
Please **do not** post student credentials, tokens, or security vulnerabilities in public GitHub Issues.

To report a security issue privately:
- Open a private **Security Advisory** on GitHub (`Security → Report a vulnerability`), or
- Email the maintainer at `kyawzayyahein.mdy@gmail.com`.
