# Passwords & Keyfiles

Every MangoWriter document is protected by a **password**. You can optionally add a
**keyfile** as a second factor, so that opening the document requires *both* something
you know (the password) and something you have (the keyfile).

## Changing a password

Use **Security → Change Password…** on an open document. MangoWriter re-encrypts the
document's key material under the new password. The document content is unchanged; only
the protection around the key is replaced.

As always, there's no recovery: if you change to a password you then forget, the
document is unrecoverable.

## What a keyfile is

A keyfile is a small `.mwk` file containing random key material. When a document is
bound to a keyfile, MangoWriter combines the keyfile with your password to unlock it.
Neither alone is enough:

- Someone who learns your password still can't open the document without the keyfile.
- Someone who copies the keyfile still can't open it without the password.

This is useful when you want to keep the unlock factor physically separate from the
document — for example, the keyfile on a USB stick you keep with you, the documents on
your laptop.

## Generating and using a keyfile

- **Security → Generate Keyfile…** creates a new `.mwk` file. Store it somewhere safe
  and separate from your documents — and **back it up**: if a document is bound to a
  keyfile and you lose the keyfile, the document can't be opened, exactly as if you'd
  lost the password.
- **Security → Load Keyfile…** loads a keyfile into the current session so it can be
  applied to saves and used for opening.
- **Security → Unload Keyfile** removes the keyfile from the session.

When you open a document that was saved with a keyfile, MangoWriter recognizes this from
the file itself and prompts for the keyfile first, then the password. You don't have to
remember which documents are keyfile-protected — the app tells you.

## Keep your factors

MangoWriter has no back door. The combination of "no stored password" and "no recovery"
is the whole point: it's what guarantees that a lost or stolen file stays unreadable. The
trade-off is that **you** are responsible for your password and (if you use one) your
keyfile. Back them up somewhere safe and separate from the documents they protect.

See also: [Security Model](Security-Model), [File Formats](File-Formats).
