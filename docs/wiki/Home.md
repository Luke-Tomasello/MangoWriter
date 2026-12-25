# MangoWriter

**A secure, offline text editor for Windows, Linux, and macOS.** MangoWriter encrypts
your documents with strong, authenticated cryptography, never writes them to disk in the
clear, and runs entirely offline — no cloud, no account, no telemetry, no AI.

This wiki covers the **portable edition**: one cross-platform codebase, the same
encrypted `.mwe` documents and `.mwk` keyfiles on every operating system.

- **Source & releases:** https://github.com/Luke-Tomasello/MangoWriter
- **Website:** https://mangowriter.net/
- **License:** free software under the [GNU GPL v3 or later](https://www.gnu.org/licenses/gpl-3.0.html)

## Start here

- **[Getting Started](Getting-Started)** — create, open, and save encrypted documents; passwords and the editor tour
- **[Command Line & Shortcuts](Command-Line)** — open a document (and keyfile) from a desktop shortcut
- **[Passwords & Keyfiles](Keyfiles)** — change your password, and add a `.mwk` keyfile as a second factor
- **[Redaction](Redaction)** — permanently black out text, in one spot or in bulk across a document
- **[Locking & the Clipboard](Session-Lock-and-Auto-Lock)** — session lock, auto-lock, and the session-bound clipboard
- **[Export & Printing](Export-and-Printing)** — plaintext, encrypted ZIP, PDF, and cross-platform printing
- **[Download & Install](Download)** — releases, platforms, and building from source
- **[Security Model](Security-Model)** — how your data is protected, and what is (and isn't) hidden
- **[File Formats](File-Formats)** — the `.mwe` document and `.mwk` keyfile formats
- **[FAQ](FAQ)**

## Videos

- [Your First Private Note — Encrypted Text Editing](https://youtu.be/MZ9mSUq64Yg)
- [One-Click Redaction — Protect Sensitive Information](https://youtu.be/03xAvteggZA)
- [Two-Factor Authentication — Password + Keyfile Protection](https://youtu.be/aSP8dWbnECE)
- [Bringing It All Together — Secure Document Sharing](https://youtu.be/coSMkToNLS4)

## At a glance

- **AES-256-GCM** authenticated encryption — secret *and* tamper-evident
- **Argon2id** password hashing — memory-hard and GPU-resistant
- **Optional keyfile** — a `.mwk` second factor; password and keyfile are both required
- **Zero plaintext at rest** — no temp files or caches; keys live in secure memory and are wiped on lock and exit
- **Session Lock & Auto-Lock** — mask the screen and clear keys on demand or after inactivity
- **Session-bound clipboard** — copied text isn't handed to other apps in the clear unless you explicitly opt in
- **Redaction** — single-click and preset-driven bulk redaction, including surname-anchored name redaction
- **Secure export & printing** — plaintext, WinZip AES-256 ZIP, PDF, and printing on every platform
- **Private by design** — 100% offline, and no third-party DLLs beyond the portable UI libraries

## Support

MangoWriter is free and open source — no ads, no tracking, no paid features. If it's
useful to you, a tip helps support development:

- **Ko-fi** (one-off, PayPal or card): https://ko-fi.com/luketomasello
- **GitHub Sponsors**: https://github.com/sponsors/Luke-Tomasello

Thank you!
