# Third-party notices

MangoWriter's encryption, key handling, and file format are first-party code. The components
below are the third-party software it uses. They fall into two groups: a small amount compiled
**in from source** inside `MangoWriter.Core` (so no binary ships for it), and the portable UI
stack it references as packages.

## Compiled in from source (no third-party binary ships)

### Isopoh.Cryptography.Argon2

The [`MangoWriter.Core/Argon2/`](MangoWriter.Core/Argon2/) sources include
Isopoh.Cryptography.Argon2 and Isopoh.Cryptography.SecureArray by Michael Heyman. The bundled
Isopoh.Cryptography.Blake2b code is based on Christian Winnerlein's implementation, adapted by
Michael Heyman. The included copy retains the original source notices and public-domain
dedications. [Upstream project](https://github.com/mheyman/Isopoh.Cryptography.Argon2) •
[CC0 1.0 Universal legal code](https://creativecommons.org/publicdomain/zero/1.0/legalcode)

### SharpZipLib

The [`MangoWriter.Core/SharpZipLib/`](MangoWriter.Core/SharpZipLib/) sources include portions of
SharpZipLib (`ICSharpCode.SharpZipLib`) by the SharpZipLib contributors, used for the
WinZip AES-256 encrypted ZIP export. The included copy retains its original notices.
[Upstream project](https://github.com/icsharpcode/SharpZipLib) •
[MIT license](https://licenses.nuget.org/MIT)

## Portable UI stack (referenced as packages)

### Avalonia UI

MangoWriter's user interface uses Avalonia, Avalonia.Desktop, and Avalonia.Themes.Fluent.
Copyright 2013–2026 © The AvaloniaUI Project.
[Upstream project](https://github.com/AvaloniaUI/Avalonia) •
[MIT license](https://licenses.nuget.org/MIT)

### AvaloniaEdit

The editing surface uses AvaloniaEdit (`Avalonia.AvaloniaEdit`) by the AvaloniaUI project and
contributors.
[Upstream project](https://github.com/AvaloniaUI/AvaloniaEdit) •
[MIT license](https://licenses.nuget.org/MIT)

### SkiaSharp

Page rendering for print and PDF export uses SkiaSharp, a .NET binding to Google's Skia graphics
library. SkiaSharp is © Microsoft Corporation and the .NET Foundation and contributors
([MIT license](https://licenses.nuget.org/MIT)); the underlying Skia library is © Google LLC
([BSD 3-Clause license](https://github.com/google/skia/blob/main/LICENSE)).
[Upstream project](https://github.com/mono/SkiaSharp)

## A note on `System.Drawing.Common`

The Windows print path references `System.Drawing.Common`. This is a **Microsoft / .NET platform
package** (MIT), in the same category as the .NET runtime and base class libraries rather than a
third-party dependency. It is referenced only for Windows printing, loaded only on Windows, and
never loaded on Linux or macOS. It is noted here for completeness.
