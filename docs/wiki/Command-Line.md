# Command Line & Desktop Shortcuts

MangoWriter can open a specific document (and optionally load its keyfile) straight from
the command line. This is mainly useful for **desktop shortcuts** — one click opens the
document you care about and prompts only for the password.

You can see this same reference in the app under **Help → Commandline…**.

## Usage

```
MangoWriter <path-to-document> [-k <path-to-keyfile>]
```

- The first non-flag argument is the **document** to open (a `.mwe` file).
- `-k <path>` optionally **preloads a keyfile** (`.mwk`). It's loaded *before* the document,
  so a keyfile-protected document finds its keyfile and only needs the password.
- `-k` is optional. Unknown flags and extra arguments are ignored.
- Enclose any path that contains spaces in quotes.

> On Windows the executable is `MangoWriter.exe`; on Linux and macOS it's `MangoWriter`.
> There is **no password argument** — MangoWriter always prompts for the password itself,
> so it never ends up in a shortcut, your shell history, or the process list.

## Examples

```powershell
MangoWriter "Passwords.mwe"
MangoWriter "Passwords.mwe" -k "Passwords.mwk"
MangoWriter "C:\Users\me\Documents\Trust.mwe" -k "E:\Keys\Trust.mwk"
```

## Creating a desktop shortcut

### Windows

1. Right-click the desktop → **New → Shortcut**.
2. For the location, point it at the executable followed by your document (and keyfile):
   ```
   "C:\Program Files\MangoWriter\MangoWriter.exe" "C:\Users\me\Documents\Passwords.mwe" -k "E:\Keys\Passwords.mwk"
   ```
3. Name it and finish. Double-clicking opens that document and prompts for the password.

You can also pin the shortcut to the Start menu or taskbar. Keeping the keyfile on a
removable drive (the `E:` above) means the shortcut only works when that drive is present.

### Linux

Create a `.desktop` launcher, for example `~/.local/share/applications/mangowriter-passwords.desktop`:

```ini
[Desktop Entry]
Type=Application
Name=Passwords (MangoWriter)
Exec=/opt/mangowriter/MangoWriter "/home/me/Documents/Passwords.mwe" -k "/media/me/keys/Passwords.mwk"
Icon=/opt/mangowriter/mango.png
Terminal=false
```

Adjust the paths to where you unpacked MangoWriter and where your files live. A shell
alias works too:

```sh
alias passwords='/opt/mangowriter/MangoWriter "$HOME/Documents/Passwords.mwe" -k "$HOME/keys/Passwords.mwk"'
```

### macOS

Run the executable inside the app bundle, passing the document (and keyfile):

```sh
open -n -a MangoWriter --args "/Users/me/Documents/Passwords.mwe" -k "/Volumes/Keys/Passwords.mwk"
```

To make it clickable, wrap that command in an **Automator** "Run Shell Script" application,
or create a small `.command` script and mark it executable (`chmod +x`).

See also: [Getting Started](Getting-Started), [Passwords & Keyfiles](Keyfiles),
[File Formats](File-Formats).
