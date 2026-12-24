# Getting Started

MangoWriter is a plain-text editor whose documents happen to be encrypted end to end.
If you've used Notepad or TextEdit, the editing part will feel familiar; the difference
is that your file is never readable without your password.

## Create your first encrypted document

1. Launch MangoWriter. It opens with an empty, untitled document.
2. Type as you normally would.
3. Choose **File → Save** (Ctrl+S). The first save asks you to pick a location and a
   **password**.
4. Enter and confirm a password. This password protects the document — there is no
   recovery and no back door (see below), so choose something you can reproduce.
5. MangoWriter writes an encrypted `.mwe` file. Nothing readable is written anywhere
   else.

To reopen it later, use **File → Open** (Ctrl+O) and enter the same password. If the
document is also protected by a keyfile, MangoWriter detects that from the file and asks
for the keyfile first — see [Passwords & Keyfiles](Keyfiles).

## The editor

MangoWriter is a focused editor, not a word processor. Common tools:

- **Edit** — Undo/Redo, Cut/Copy/Paste/Delete, Select All, **Find** (Ctrl+F),
  **Find Next/Previous** (F3 / Shift+F3), **Replace** (Ctrl+H), and **Go To** line
  (Ctrl+G). Right-click in the text for the same editing commands.
- **Format** — **Word Wrap** and **Font…** (family and size).
- **View** — **Zoom In/Out/Reset** and a **Line Numbers** toggle.
- **Open Recent** — a list of recently opened documents. You can clear it at any time,
  and whether it records anything at all is controlled by **Admin → Track Recent Files**
  (on by default; turning it off clears the history).

## Passwords, and why there's no recovery

MangoWriter derives your document key from your password with **Argon2id** and encrypts
with **AES-256-GCM**. The password is never stored — not in the file, not on disk, not
anywhere. That's what makes the document secure, and it's also why **a lost password
means lost data**. There is no reset link and no master key. Keep your password; if the
document matters, keep a backup of the password somewhere safe and separate.

For a second factor you can add a **keyfile** so that the password alone is not enough.
See [Passwords & Keyfiles](Keyfiles).

## Staying secure while you work

- **Security → Lock Session** masks the screen and clears your keys instantly; you
  re-authenticate to continue.
- **Security → Auto-Lock…** locks the session automatically after a period of
  inactivity.
- Text you copy stays bound to MangoWriter and isn't exposed to other apps in the clear
  unless you explicitly enable the plaintext clipboard.

See [Locking & the Clipboard](Session-Lock-and-Auto-Lock) for details.

## Opening a document from a shortcut

You can launch MangoWriter with a document (and optional keyfile) already selected — handy
for a desktop shortcut that opens your document and just asks for the password:

```
MangoWriter "Passwords.mwe" -k "Passwords.mwk"
```

See [Command Line & Shortcuts](Command-Line) for per-platform shortcut instructions.

## Next steps

- [Command Line & Shortcuts](Command-Line)
- [Passwords & Keyfiles](Keyfiles)
- [Redaction](Redaction)
- [Export & Printing](Export-and-Printing)
- [Security Model](Security-Model)
