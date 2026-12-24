# Redaction

Redaction **permanently removes** text from your document and replaces it with a redaction
mark. Unlike hiding or formatting, redacted text is gone — it is not recoverable from the
document afterward. Use it to strip names, numbers, and other sensitive details before you
export or share.

## Redact a selection

Select some text and choose **Edit → Redact** (Ctrl+Shift+R), or right-click and choose
**Redact**. The selection is replaced with a redaction mark.

## Bulk redaction

**Edit → Redaction…** (Ctrl+Alt+R) opens the redaction dialog, where you describe what to
remove and apply it across the whole document at once.

The dialog supports:

- **Literal text** — redact every occurrence of a word or phrase.
- **Regular expressions** — match patterns (for example, account or phone-number shapes).
  The find box turns yellow in regex mode.
- **Surname-anchored names** — the most powerful mode for redacting people. Enter the
  surnames you care about as a pipe-separated list (for example
  `barrett|hamilton|hu|pruitt|lin`). MangoWriter finds those surnames and expands each
  match outward to cover the whole name as it appears — first and middle names, and
  hyphenated compounds such as `Hamilton-Pruitt`. The find box turns green in surname
  mode to show you're redacting names rather than literal text.

Review the document after a bulk redaction. Because redaction is permanent, it's worth
confirming the result before you save over the original — consider working on a copy for
anything irreversible.

## Why "permanent" matters

Some tools "redact" by drawing a black box over text that is still present underneath, so
the original leaks when the file is copied or converted. MangoWriter's redaction removes
the characters from the document's content, so there is nothing underneath to recover.

See also: [Export & Printing](Export-and-Printing), [Security Model](Security-Model).
