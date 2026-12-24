# FAQ

### I forgot my password. How do I recover my document?

You can't, and neither can anyone else — including us. MangoWriter has no recovery
mechanism, master key, or back door. This is intentional: it's the property that makes a
stolen `.mwe` file useless to a thief. Keep your password (and keyfile, if you use one)
backed up somewhere safe.

### Is my document ever written to disk unencrypted?

No. Content is encrypted before it is written, and MangoWriter does not create plaintext
temp files or caches. The only way to produce plaintext is to deliberately export or print
(both of which re-authenticate first). See [Security Model](Security-Model).

### Do I need a keyfile?

No — a password alone fully protects a document. A keyfile is an optional *second factor*
for when you want unlocking to require something you have as well as something you know.
See [Passwords & Keyfiles](Keyfiles).

### Can I open my old MangoWriter documents in the portable edition?

Yes. The `.mwe` document and `.mwk` keyfile formats are the same as earlier Windows
editions, so existing documents and keyfiles open unchanged with the same credentials.

### Does MangoWriter connect to the internet?

No. It runs **100% offline** — no telemetry, no accounts, no cloud, no update check that
phones home, no AI. You can run it on an air-gapped machine.

### Is it really cross-platform? Is it the same app?

Yes. The portable edition is one codebase built on Avalonia, running on Windows, Linux, and
macOS, with the same encrypted file formats on all three. A document is portable between
platforms.

### Why does Windows SmartScreen / macOS Gatekeeper warn about it?

The GitHub release builds aren't code-signed/notarized, so the OS warns about an unknown
publisher. You can allow it — see [Download & Install](Download). The signed Windows
installer from [mangowriter.net](https://mangowriter.net/) is the same application without
the warning.

### Does redaction really remove the text?

Yes. Redaction removes the characters from the document's content and replaces them with a
mark; it does not merely cover them. There's nothing underneath to recover afterward. See
[Redaction](Redaction).

### How is this different from MangoSeal?

MangoWriter encrypts individual *documents* you edit. [MangoSeal](https://github.com/Luke-Tomasello/MangoSeal)
encrypts entire *folder trees* — every file and even the file and folder names — for files
you already have. They solve different problems and work well together.

### Is it free? How can I support it?

It's free and open source under the GPL v3 — no ads, no tracking, no paid tiers. If it's
useful to you, you can tip on [Ko-fi](https://ko-fi.com/luketomasello) or sponsor via
[GitHub Sponsors](https://github.com/sponsors/Luke-Tomasello). Thank you!
