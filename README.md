# MangoWriter

**A secure, offline text editor for Windows.** MangoWriter protects your words
from the moment you type them: documents are encrypted with strong, authenticated
cryptography, never written to disk in the clear, and the app runs entirely
offline — no cloud, no account, no telemetry, no AI.

It's built for anyone who writes something they'd rather not leave lying around in
plaintext: legal, finance, and compliance drafts; research and journalism notes;
or ordinary private files at home — passwords, trusts, deeds, journals.

Website: **https://mangowriter.net/**

## Why MangoWriter

**Strong, authenticated encryption**
- Documents are encrypted with **AES‑256‑GCM**, so a file is both kept secret and
  tamper‑evident: if an encrypted document is altered, authentication fails and
  MangoWriter refuses to open it rather than show you corrupted or forged text.
- Your password is hashed with **Argon2id**, a modern memory‑hard key‑derivation
  function that resists brute‑force and GPU cracking.
- Optional **keyfile** (a second factor): combine a 128‑byte `.mwk` keyfile with
  your password so that neither alone can open the document.

**Nothing sensitive left behind**
- **Zero plaintext at rest** — content is encrypted before it ever touches
  storage. No temp files, no caches; only the encrypted document is written.
- Keys live in **secure memory** while a document is unlocked and are **wiped**
  on lock, on auto‑lock timeout, and on exit; sensitive buffers are zeroed after
  use. Your password is never written to disk.
- Optional **encrypted automatic backups** to a folder you choose.

**Stay locked down while you work**
- **Session Lock** — one click masks the screen and clears keys; you
  re‑authenticate to continue.
- **Auto‑Lock** after a configurable period of inactivity.
- **Session‑bound clipboard** — text you copy inside MangoWriter isn't readable
  by other applications.
- Sensitive operations (printing, exporting to plaintext or ZIP) require
  **re‑authentication**.

**Redaction**
- **Permanently** black out text — single‑click redaction of a selection, plus
  **bulk redaction** across a whole document using reusable presets.

**Secure export**
- Export to plaintext or to a **password‑protected (encrypted) ZIP** when you need
  to share.

**Private by design**
- Runs **100% offline** — no network, no telemetry, no cloud, no account, no AI.

## Download

Ready‑to‑run, self‑contained Windows (x64) builds are published on the
[**Releases**](https://github.com/Luke-Tomasello/MangoWriter/releases/latest) page —
no .NET install required.

> **Note:** the GitHub release build is **not code‑signed**, so Windows SmartScreen
> may warn on first run. The signed installer and portable builds from
> [mangowriter.net](https://mangowriter.net/) are the same binaries with an
> Organization Validation (OV) signature and timestamp.

## Build from source

You'll need Windows x64 with the **.NET 8 SDK** and the Windows Desktop runtime,
or Visual Studio with the **.NET desktop development** workload.

```powershell
dotnet build MangoWriter.sln -c Release
dotnet run --project MangoWriter.csproj -c Release
```

The build has no NuGet dependencies — Argon2 (Isopoh) and SharpZipLib are included
as source.

## Using it

Open **Help → Tutorial** in the editor for a walkthrough of passwords, keyfiles,
encryption, and redaction. You can also open a document (and optional keyfile)
from the command line:

```powershell
MangoWriter.exe "Documents\Private Notes.mwe" -k "E:\Private Notes.mwk"
```

File formats: encrypted documents use `.mwe`; keyfiles use `.mwk`. Existing
MangoWriter documents open with the same format and credentials.

## Support

MangoWriter is free and open source — no ads, no tracking, no paid features. If it's
useful to you, a tip helps support development:

- **Ko-fi (one-off, PayPal or card):** https://ko-fi.com/luketomasello
- **GitHub Sponsors:** https://github.com/sponsors/Luke-Tomasello

Thank you!

## License

MangoWriter is free software, licensed under the **GNU General Public License,
version 3** — see [LICENSE.txt](LICENSE.txt). You may use, study, share, and
modify it; if you distribute it or a modified version, you must pass on the same
freedoms under the GPL and make the corresponding source available.

Copyright © 2025–2026 Tomasello Software.

Bundled components are under their own, GPL‑compatible licenses (SharpZipLib: MIT;
Isopoh Argon2: CC0) — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
