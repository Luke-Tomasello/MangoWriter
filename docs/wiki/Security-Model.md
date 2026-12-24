# Security Model

This page describes what MangoWriter protects, how, and — just as important — what it does
*not* protect. Security tools earn trust by being honest about their limits.

## What protects your document

- **Encryption:** document content is encrypted with **AES-256-GCM**, an authenticated
  cipher. "Authenticated" means tampering is detectable: if a stored document is altered or
  truncated, authentication fails and MangoWriter refuses to open it rather than show you
  forged or corrupted text.
- **Key derivation:** your password is stretched into a key with **Argon2id**, a
  memory-hard function designed to make brute-force and GPU-accelerated guessing expensive.
- **Optional keyfile:** a `.mwk` keyfile can be required *in addition* to the password, so
  that neither factor alone opens the document. See [Passwords & Keyfiles](Keyfiles).

## No plaintext at rest

- Content is encrypted **before** it is written. MangoWriter does not write temp files,
  swap copies, or caches of your document in the clear; only the encrypted `.mwe` is
  written.
- Keys and sensitive buffers live in memory only while the document is unlocked, and are
  **wiped** on lock, on auto-lock, and on exit. Your password is never written to disk.
- The clipboard is **session-bound** by default, so copied text isn't exposed to other
  applications in the clear unless you explicitly enable the plaintext clipboard.
- Operations that create plaintext — printing and plaintext/ZIP export —
  **re-authenticate** first, so an unattended unlocked session can't be quietly drained.

## No back door

There is no recovery mechanism, master key, or reset. A document can only be opened with
its password (and keyfile, if set). This is deliberate: it's the property that makes a
lost or stolen file worthless to anyone but you. The cost is that **you** must keep your
password and keyfile — lose them and the data is gone.

## What is *not* hidden

MangoWriter protects the *content* of a document. It does not hide:

- **That the file exists**, its **name**, its **size**, and its on-disk timestamps — these
  are properties of the file in your filesystem, not of MangoWriter.
- **How much you wrote** — ciphertext length tracks content length.

If you need to conceal the existence, names, and structure of a whole set of files, that's
a different job — see [MangoSeal](https://github.com/Luke-Tomasello/MangoSeal), which
encrypts entire folder trees including every file and folder name.

## What MangoWriter can't defend against

No document encryptor can protect you from a compromised *running* environment. While a
document is open and unlocked, its content is necessarily in memory and on your screen. So
MangoWriter does not defend against:

- **Malware on your machine** — a keylogger can capture your password as you type it; a
  screen grabber can read an unlocked document.
- **An attacker at your unlocked session** — lock the session (or rely on auto-lock) when
  you step away.
- **A weak password** — Argon2id raises the cost of guessing, but a short or common
  password is still the weakest link. Choose a strong one.

## First-party by design

The encryption, key handling, and file format are **first-party** code. Besides the
portable UI libraries (Avalonia, AvaloniaEdit, SkiaSharp), MangoWriter contains no
third-party DLLs: Argon2 (Isopoh) and SharpZipLib are compiled **in from source** rather
than shipped as binaries, and the application makes **no network connections** of any
kind — no updates phoned home, no telemetry, no accounts.

(`System.Drawing.Common`, used for Windows printing, is a Microsoft/.NET package in the
same category as the runtime, not a third-party dependency — and on Linux and macOS it is
never loaded at runtime.)

See also: [Passwords & Keyfiles](Keyfiles), [Redaction](Redaction),
[File Formats](File-Formats).
