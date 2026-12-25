# MangoWriter

**A secure, offline text editor for Windows, Linux, and macOS.** MangoWriter protects
your words from the moment you type them: documents are encrypted with strong,
authenticated cryptography, never written to disk in the clear, and the app runs entirely
offline — no cloud, no account, no telemetry, no AI.

It's built for anyone who writes something they'd rather not leave lying around in
plaintext: legal, finance, and compliance drafts; research and journalism notes; or
ordinary private files at home — passwords, trusts, deeds, journals.

This is the **portable edition** — one cross-platform codebase, the same encrypted
`.mwe` documents and `.mwk` keyfiles on every operating system. Website:
**https://mangowriter.net/**

## Videos

- [Your First Private Note — Encrypted Text Editing](https://youtu.be/MZ9mSUq64Yg)
- [One-Click Redaction — Protect Sensitive Information](https://youtu.be/03xAvteggZA)
- [Two-Factor Authentication — Password + Keyfile Protection](https://youtu.be/aSP8dWbnECE)
- [Bringing It All Together — Secure Document Sharing](https://youtu.be/coSMkToNLS4)

## Why MangoWriter

**Strong, authenticated encryption**
- Documents are encrypted with **AES-256-GCM**, so a file is both kept secret and
  tamper-evident: if an encrypted document is altered, authentication fails and
  MangoWriter refuses to open it rather than show you corrupted or forged text.
- Your password is hashed with **Argon2id**, a modern memory-hard key-derivation
  function that resists brute-force and GPU cracking.
- Optional **keyfile** (a second factor): combine a `.mwk` keyfile with your password
  so that neither alone can open the document.

**Nothing sensitive left behind**
- **Zero plaintext at rest** — content is encrypted before it ever touches storage.
  No temp files, no caches; only the encrypted document is written.
- Keys live in **secure memory** while a document is unlocked and are **wiped** on lock,
  on auto-lock timeout, and on exit; sensitive buffers are zeroed after use. Your
  password is never written to disk.
- Optional **encrypted automatic backups** to a folder you choose.

**Stay locked down while you work**
- **Session Lock** — one action masks the screen and clears keys; you re-authenticate
  to continue.
- **Auto-Lock** after a configurable period of inactivity.
- **Session-bound clipboard** — text you copy inside MangoWriter isn't handed to other
  applications in the clear. Allowing the plaintext clipboard is an explicit, guarded
  opt-in.
- Sensitive operations (printing, exporting to plaintext or ZIP) require
  **re-authentication**.

**Redaction**
- **Permanently** black out text — single-click redaction of a selection, plus
  **bulk redaction** across a whole document using reusable presets, including
  surname-anchored name redaction that catches first/middle names and hyphenated
  compounds around the names you list.

**Secure export and printing**
- Export to **plaintext** (`.txt`), to a **password-protected (WinZip AES-256) ZIP**
  that 7-Zip/WinRAR open with the same password, or to **PDF**.
- Print and print-preview on every platform: Windows printing and a cross-platform
  path that renders the page and pipes it to the system printer.

**Private by design**
- Runs **100% offline** — no network, no telemetry, no cloud, no account, no AI.
- The encryption, key handling, and file format are all **first-party** code. Besides
  the portable UI libraries, MangoWriter contains no third-party DLLs: Argon2 (Isopoh)
  and SharpZipLib are compiled **in from source**, not shipped as binaries. See
  [Security Model](https://github.com/Luke-Tomasello/MangoWriter/wiki/Security-Model).

## Download

Ready-to-run, self-contained builds are published on the
[**Releases**](https://github.com/Luke-Tomasello/MangoWriter/releases/latest) page —
no .NET install required. Choose `win-x64` for Windows, `linux-x64` for Linux,
`osx-x64` for Intel Macs, or `osx-arm64` for Apple silicon.

> **Note:** the GitHub release builds are **not code-signed**, so Windows SmartScreen
> may warn on first run, and macOS Gatekeeper may require you to allow the app in
> System Settings. See [Download & Install](https://github.com/Luke-Tomasello/MangoWriter/wiki/Download)
> for per-platform launch instructions.

## Build from source

You'll need the **.NET 8 SDK**.

```powershell
dotnet build MangoWriter.sln -c Release
dotnet run --project MangoWriter/MangoWriter.csproj -c Release
```

Build a self-contained app for a specific platform:

```powershell
dotnet publish MangoWriter/MangoWriter.csproj -c Release -r win-x64 --self-contained true
```

Use `linux-x64`, `osx-x64`, or `osx-arm64` for the other platforms. The UI is built on
**Avalonia** (with AvaloniaEdit and SkiaSharp); those portable UI packages are the only
third-party binaries. The crypto engine (`MangoWriter.Core`) has no third-party package
binaries — Argon2 and SharpZipLib are included as source.

## Using it

Open **Help → Tutorial** in the editor for a walkthrough of passwords, keyfiles,
encryption, and redaction. You can also open a document (and optional keyfile) from the
command line:

```powershell
MangoWriter "Documents/Private Notes.mwe" -k "E:/Private Notes.mwk"
```

File formats: encrypted documents use `.mwe`; keyfiles use `.mwk`. These are the same
formats and credentials used by earlier Windows editions of MangoWriter, so existing
documents open unchanged.

## Support

MangoWriter is free and open source — no ads, no tracking, no paid features. If it's
useful to you, a tip helps support development:

- **Ko-fi (one-off, PayPal or card):** https://ko-fi.com/luketomasello
- **GitHub Sponsors:** https://github.com/sponsors/Luke-Tomasello

Thank you!

## License

MangoWriter is free software, licensed under the **GNU General Public License,
version 3** — see [LICENSE.txt](LICENSE.txt). You may use, study, share, and modify it;
if you distribute it or a modified version, you must pass on the same freedoms under the
GPL and make the corresponding source available.

Copyright © 2025–2026 Luke Tomasello.

Bundled components are under their own, GPL-compatible licenses (SharpZipLib: MIT;
Isopoh Argon2: CC0) — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
