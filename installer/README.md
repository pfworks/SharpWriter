# The #Writer installer

A Windows installer built with [Inno Setup 6](https://jrsoftware.org/isinfo.php).

## Building it

```powershell
winget install JRSoftware.InnoSetup                     # once
powershell -File installer\build-installer.ps1          # unsigned
powershell -File installer\build-installer.ps1 -CertThumbprint <thumbprint> [-TimestampServer <url>]
```

The installer comes out as `publish\installer\SharpWriter-<version>-setup.exe`. The version is
read from the built `SharpWriter.exe`, so it follows `<Version>` in `SharpWriter.csproj`.

`build-installer.ps1` does three things:
1. publishes the app framework-dependent for `win-x64` into `publish\installer\app`;
2. if given a certificate, signs `SharpWriter.exe` and `SharpWriter.dll`;
3. compiles `SharpWriter.iss`. With a certificate, Inno Setup signs the installer and the
   uninstaller it builds as well.

## Signing

`sign.ps1` signs with a certificate from the current user's store, using Windows' own
`Set-AuthenticodeSignature`. No Windows SDK is needed. It fails if the file does not end up
carrying that certificate's signature.

For now the certificate is a self-signed one made by `new-test-certificate.ps1`. That makes
the signing step work end to end, but Windows does not trust it: SmartScreen still warns,
and a signature check reports `UnknownError` (an untrusted root). To sign properly, put a
real code-signing certificate in `Cert:\CurrentUser\My` and pass its thumbprint; nothing
else changes. A real certificate should also get a timestamp (`-TimestampServer`), so the
signature outlives the certificate. The certificate is never part of the repository.

## What it installs

- **For the current user, or for everyone.** The first page asks. Per-user needs no
  administrator rights and goes to `%LOCALAPPDATA%\Programs\SharpWriter`; for everyone goes
  to `Program Files` and asks for rights. `/CURRENTUSER` or `/ALLUSERS` choose on the
  command line.
- **.NET 8 or later is required, not bundled.** Setup looks for the .NET Runtime (`Microsoft.NETCore.App`)
  and, if it is missing, offers the download page and stops. The app rolls forward to a
  later .NET when 8 is not installed.
- **File types.** `.swdoc` opens in #Writer, with its icon. `.docx` and `.rtf` get #Writer
  under Open With; the program that opens them by default is left alone. #Writer is also
  registered under `Applications`, so Open With lists it by name.
- **Shortcuts.** One in the Start menu, and a desktop one if ticked (it is not by default).
  `/NOICONS` skips the Start menu.

## Uninstalling

Uninstalling removes the program, its shortcuts and every registry entry it made. Keys
under `.docx` and `.rtf` are removed only if nothing else is left in them.

Settings, crash-recovery snapshots and the personal dictionary live in
`%APPDATA%\SharpWriter`, outside the installation. Uninstalling **asks** whether to remove
them, and keeps them unless told otherwise. A silent uninstall (`/VERYSILENT`) keeps them
unless run with `/REMOVEUSERDATA=yes`.

## The icon

`make-icon.ps1` drew `SharpWriter\Assets\sharpwriter.ico`: "#W" on DOS blue with an amber
cursor bar, drawn separately at each size from 16 to 256 pixels. Run it again only to
change the design. The `.ico` is committed.
