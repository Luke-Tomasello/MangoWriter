# MangoWriter

MangoWriter is a Windows text editor for writing and storing sensitive
documents. It opens text and MangoWriter `.mwe` files, saves encrypted
documents, and supports password and optional keyfile protection. It also
includes text search, redaction, session locking, and encrypted ZIP export.

## Build and run

Use Windows x64 with the .NET 8 SDK and Windows Desktop runtime, or open
`MangoWriter.sln` in Visual Studio with the .NET desktop development workload.

```powershell
dotnet build MangoWriter.sln -c Release
dotnet run --project MangoWriter.csproj -c Release
```

Open **Help > Tutorial** in the editor for help with passwords, keyfiles,
encryption, and redaction. You can also pass a document and optional keyfile
on the command line.

```powershell
dotnet run --project MangoWriter.csproj -c Release -- "Documents\Private Notes.mwe" -k "E:\Private Notes.mwk"
```

Existing MangoWriter documents use the same file format and credentials.

## License

MangoWriter is available under the [MIT license](LICENSE.txt). Bundled
components have their own [notices and licenses](THIRD-PARTY-NOTICES.md).
