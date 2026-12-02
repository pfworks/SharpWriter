; The #Writer installer, for Inno Setup 6. Built by build-installer.ps1, which
; publishes the app and passes the defines below; see installer\README.md.
;
; Decisions (FEATURES.md, Phase 6):
;  - framework-dependent: .NET 8 or later is required, checked for, not bundled;
;  - per-user or per-machine is the installing person's choice;
;  - .swdoc belongs to #Writer; .docx, .rtf and .odt are offered under Open With,
;    never taken over as the default;
;  - uninstalling asks before removing settings, and keeps them unless told to.

#ifndef PublishDir
  #define PublishDir "..\publish\installer\app"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish\installer"
#endif

#define AppExe "SharpWriter.exe"
#define AppName "#Writer"
#define AppVersion GetVersionNumbersString(AddBackslash(PublishDir) + AppExe)

[Setup]
; Never change the AppId: it is how an upgrade finds the installation it replaces.
AppId={{8F3A2C41-6B7E-4D2A-9C1F-5E0B7A3D9C21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=SharpWriter
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}

; Installs for the current user by default, without asking for administrator
; rights; the first page offers "for all users" instead, which then asks.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DefaultDirName={autopf}\SharpWriter
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

OutputDir={#OutputDir}
OutputBaseFilename=SharpWriter-{#AppVersion}-setup
SetupIconFile=..\SharpWriter\Assets\sharpwriter.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
ChangesAssociations=yes

#ifdef SignTool
; build-installer.ps1 defines the swsign tool when given a certificate.
SignTool=swsign
SignedUninstaller=yes
#endif

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{#AppName} User Manual"; Filename: "{app}\SharpWriter-User-Manual.pdf"; Check: FileExists(ExpandConstant('{app}\SharpWriter-User-Manual.pdf'))
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; HKA is HKCU\Software\Classes for a per-user install, HKLM for a per-machine one.

; .swdoc is #Writer's own format.
Root: HKA; Subkey: "Software\Classes\.swdoc"; ValueType: string; ValueName: ""; ValueData: "SharpWriter.Document"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\.swdoc\OpenWithProgids"; ValueType: string; ValueName: "SharpWriter.Document"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\SharpWriter.Document"; ValueType: string; ValueName: ""; ValueData: "#Writer Document"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SharpWriter.Document\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\SharpWriter.Document\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; Word documents and RTF: offered under Open With, the default left alone.
; The extension keys are removed only if nothing else is left in them.
Root: HKA; Subkey: "Software\Classes\.docx"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\.docx\OpenWithProgids"; ValueType: string; ValueName: "SharpWriter.Docx"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\SharpWriter.Docx"; ValueType: string; ValueName: ""; ValueData: "Word Document"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SharpWriter.Docx\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\SharpWriter.Docx\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

Root: HKA; Subkey: "Software\Classes\.rtf"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\.rtf\OpenWithProgids"; ValueType: string; ValueName: "SharpWriter.Rtf"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\SharpWriter.Rtf"; ValueType: string; ValueName: ""; ValueData: "Rich Text Document"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SharpWriter.Rtf\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\SharpWriter.Rtf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; OpenDocument Text (Phase 56): offered under Open With, as Word's and RTF are.
Root: HKA; Subkey: "Software\Classes\.odt"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\.odt\OpenWithProgids"; ValueType: string; ValueName: "SharpWriter.Odt"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\SharpWriter.Odt"; ValueType: string; ValueName: ""; ValueData: "OpenDocument Text"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SharpWriter.Odt\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\SharpWriter.Odt\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; The application itself, so Open With lists it by name with what it reads.
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".swdoc"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".docx"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".rtf"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".odt"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".txt"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  DotNetDownload = 'https://dotnet.microsoft.com/download/dotnet/8.0';

{ Whether a .NET runtime of version 8 or later is installed: #Writer runs on
  .NET 8, or rolls forward to a later one. Looks where the official installers
  put it, for both machine-wide and DOTNET_ROOT installs. }
function HasRuntimeIn(Root: String): Boolean;
var
  Found: TFindRec;
  Major: Integer;
begin
  Result := False;
  if FindFirst(AddBackslash(Root) + 'shared\Microsoft.NETCore.App\*', Found) then
  try
    repeat
      if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (Found.Name <> '.') and (Found.Name <> '..') then
      begin
        Major := StrToIntDef(Copy(Found.Name, 1, Pos('.', Found.Name + '.') - 1), 0);
        if Major >= 8 then Result := True;
      end;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function DotNetInstalled: Boolean;
begin
  Result := HasRuntimeIn(ExpandConstant('{commonpf64}\dotnet')) or
            ((GetEnv('DOTNET_ROOT') <> '') and HasRuntimeIn(GetEnv('DOTNET_ROOT')));
end;

function InitializeSetup: Boolean;
var
  Ignored: Integer;
begin
  Result := DotNetInstalled;
  if Result then Exit;

  if WizardSilent then
    Log('.NET 8 or later is not installed; #Writer needs it. ' + DotNetDownload)
  else if MsgBox('#Writer needs the .NET Runtime, version 8 or later, which is not installed.' + #13#10#13#10 +
                 'Open the download page now? Install the .NET 8 Runtime from it, then run this setup again.',
                 mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', DotNetDownload, '', '', SW_SHOWNORMAL, ewNoWait, Ignored);
end;

{ Settings, crash-recovery snapshots and the personal dictionary live in the
  user's roaming profile, outside the installation. Kept unless the person
  uninstalling says otherwise; a silent uninstall keeps them unless run with
  /REMOVEUSERDATA=yes. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;

  Data := ExpandConstant('{userappdata}\SharpWriter');
  if not DirExists(Data) then Exit;

  if UninstallSilent then
  begin
    if CompareText(ExpandConstant('{param:REMOVEUSERDATA|no}'), 'yes') = 0 then
      DelTree(Data, True, True, True);
  end
  else if MsgBox('Also remove your #Writer settings, crash-recovery snapshots and personal dictionary?' + #13#10#13#10 +
                 Data + #13#10#13#10 +
                 'Choose No to keep them, for when #Writer is installed again.',
                 mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(Data, True, True, True);
end;
