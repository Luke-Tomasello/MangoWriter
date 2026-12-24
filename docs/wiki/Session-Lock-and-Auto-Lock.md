# Locking & the Clipboard

MangoWriter assumes you sometimes step away from the keyboard, and that other programs on
your machine shouldn't get a free copy of what you're writing. Two features cover that:
locking and the session-bound clipboard.

## Session Lock

**Security → Lock Session** immediately:

- masks the editor so the content is no longer on screen, and
- clears your keys from memory.

To continue, you re-authenticate (your password, plus keyfile if the document uses one).
Locking is instant and doesn't close the document — it just makes it inaccessible until
you prove you're you again.

## Auto-Lock

**Security → Auto-Lock…** locks the session automatically after a period of inactivity
you choose. This protects a document you left open when you walked away without locking it
yourself. The toggle in the menu shows whether auto-lock is currently on.

## The session-bound clipboard

By default, text you cut or copy inside MangoWriter is **kept within MangoWriter** — it
isn't placed on the system clipboard where other applications (and clipboard-history
tools) could read it in the clear. You can paste it back into your document normally.

If you genuinely need to paste into another application, **Security → Allow Plaintext
Clipboard** turns this off. Because it lowers the document's protection, enabling it is a
deliberate, guarded action rather than a silent default.

## Re-authentication for sensitive actions

Operations that move your content out of its encrypted form — **printing**, and
**exporting** to plaintext or to a ZIP — ask you to re-authenticate first. This makes it
hard for someone at a momentarily unattended, unlocked session to quietly extract the
document in the clear.

See also: [Security Model](Security-Model), [Export & Printing](Export-and-Printing).
