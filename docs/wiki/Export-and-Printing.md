# Export & Printing

MangoWriter keeps your document encrypted at rest, but sometimes you need to get the
content *out* — to share it, archive it, or put it on paper. These paths are deliberate
and, where they produce plaintext, guarded by re-authentication.

## Export As…

**File → Export As…** writes the current document to one of three formats:

- **Plaintext (`.txt`)** — the raw text, unencrypted. Use this only when you intend the
  result to be readable by anything.
- **Encrypted ZIP (`.zip`)** — a password-protected archive using **WinZip AES-256**. It's
  a standard archive: 7-Zip and WinRAR open it with the same password you set. This is the
  safe way to hand a document to someone else who doesn't run MangoWriter.
- **PDF** — a rendered, printable document with real font metrics.

Because plaintext and ZIP export move your content out of its encrypted form, MangoWriter
asks you to re-authenticate first.

> **Redact before you export.** Export reproduces whatever is in the document. If you need
> to remove sensitive details, [redact](Redaction) them first — redaction is permanent, so
> the exported copy won't contain them.

## Printing

**File → Print…** (Ctrl+P) and **File → Print Preview…** work on every platform:

- On **Windows**, MangoWriter uses the standard Windows printing stack.
- On **Linux and macOS**, it renders the page and sends it to the system printer through
  the standard printing service. No temporary plaintext file is written for the printer.

**File → Page Setup…** sets margins and the optional header/footer used by both PDF export
and printing, so your printed and exported pages match.

Printing, like plaintext export, re-authenticates first.

See also: [Security Model](Security-Model), [Redaction](Redaction).
