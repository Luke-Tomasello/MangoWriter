# Download & Install

Ready-to-run, self-contained builds are published on the
[**Releases**](https://github.com/Luke-Tomasello/MangoWriter/releases/latest) page. They
include everything needed to run — **no .NET install required**.

Pick the archive for your platform:

| Platform | Archive |
|---|---|
| Windows (64-bit) | `win-x64` |
| Linux (64-bit) | `linux-x64` |
| Intel Macs | `osx-x64` |
| Apple silicon (M1 and later) | `osx-arm64` |

## Windows

Unzip and run `MangoWriter.exe`. The release build is **not code-signed**, so Windows
SmartScreen may warn on first run ("Windows protected your PC"). Choose **More info →
Run anyway**. The signed installer from [mangowriter.net](https://mangowriter.net/) is the
same application without that warning.

## Linux

Unzip, make the launcher executable if needed (`chmod +x MangoWriter`), and run it. For
printing, a working **CUPS** setup with the `lp` command is used (install your
distribution's CUPS client package if `lp` isn't present).

## macOS

Unzip and run the app. Because the build isn't notarized, macOS Gatekeeper may block it on
first launch. Allow it in **System Settings → Privacy & Security** (there's an "Open
Anyway" button after the first blocked attempt), or right-click the app and choose **Open**.

## Build from source

You'll need the **.NET 8 SDK**.

```powershell
dotnet build MangoWriter.sln -c Release
dotnet run --project MangoWriter/MangoWriter.csproj -c Release
```

Produce a self-contained build for one platform:

```powershell
dotnet publish MangoWriter/MangoWriter.csproj -c Release -r linux-x64 --self-contained true
```

Use `win-x64`, `osx-x64`, or `osx-arm64` for the others. The UI uses **Avalonia**
(AvaloniaEdit, SkiaSharp); those portable packages are the only third-party binaries. The
crypto engine has no third-party package binaries — Argon2 (Isopoh) and SharpZipLib are
compiled in from source.

See also: [Getting Started](Getting-Started), [Security Model](Security-Model).
