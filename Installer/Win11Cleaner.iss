; Win11Cleaner.iss — Official Inno Setup 6 Installer Script (Arabic + English)
; Author: Mohamad Saad (maahmd@gmail.com)
; Builds: WinMax_Setup_v{#AppVersion}.exe (Seamless in-place upgrade preserving ProgramData & AppId)

#ifndef AppVersion
  #define AppVersion "15.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish_out"
#endif
#ifndef OutputDir
  #define OutputDir "..\installer_out"
#endif

[Setup]
; Fixed AppId so future installer versions upgrade in place cleanly
AppId={{7E4A6F21-9B83-4C5E-A2D1-6F8B9C10D4E2}
AppName=WinMax
AppVersion={#AppVersion}
AppVerName=WinMax v{#AppVersion}
AppPublisher=Mohamad Saad
AppPublisherURL=https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS
AppSupportURL=https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/issues
AppUpdatesURL=https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/releases/latest
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany=Mohamad Saad
VersionInfoDescription=WinMax Setup
VersionInfoCopyright=Copyright (C) 2026 Mohamad Saad (maahmd@gmail.com)
DefaultDirName={autopf}\Win11Cleaner
DefaultGroupName=WinMax
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=admin
WizardStyle=modern
ShowLanguageDialog=yes
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\Win11Cleaner.exe
UninstallDisplayName=WinMax
OutputDir={#OutputDir}
OutputBaseFilename=WinMax_Setup_v{#AppVersion}
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=force
RestartApplications=no

[Languages]
#ifdef UseArabic
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Remove legacy pre-WinMax shortcuts when upgrading in place so no duplicates remain
Type: files; Name: "{autodesktop}\Win11 Post-Format Cleaner.lnk"
Type: filesandordirs; Name: "{commonprograms}\Win11 Post-Format Cleaner"

[Files]
Source: "{#PublishDir}\Win11Cleaner.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "installed.flag"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\Undo_All_Policies.reg"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\WinMax"; Filename: "{app}\Win11Cleaner.exe"; IconFilename: "{app}\Win11Cleaner.exe"
Name: "{group}\{cm:UninstallProgram,WinMax}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\WinMax"; Filename: "{app}\Win11Cleaner.exe"; IconFilename: "{app}\Win11Cleaner.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Win11Cleaner.exe"; Description: "{cm:LaunchProgram,WinMax}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
; Stop & remove all Win11Cleaner scheduled tasks cleanly when uninstalling (ProgramData backups/logs stay untouched)
Filename: "{sys}\schtasks.exe"; Parameters: "/End /TN ""\Win11Cleaner\GameRamWatcher"""; Flags: runhidden; RunOnceId: "StopGameRamWatcherTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""\Win11Cleaner\GameRamWatcher"" /F"; Flags: runhidden; RunOnceId: "RemoveGameRamWatcherTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""\Win11Cleaner\ScheduledAppUpdates"" /F"; Flags: runhidden; RunOnceId: "RemoveScheduledAppUpdatesTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""\Win11Cleaner\ScheduledCloudBackup"" /F"; Flags: runhidden; RunOnceId: "RemoveScheduledCloudBackupTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""\Win11Cleaner\ScheduledDeepClean"" /F"; Flags: runhidden; RunOnceId: "RemoveScheduledCleanupTask"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  DataDir, SettingsFile, LangFile, LangCode: string;
begin
  if CurStep = ssPostInstall then
  begin
    DataDir := ExpandConstant('{commonappdata}\Win11Cleaner\Data');
    SettingsFile := DataDir + '\settings.json';
    if not FileExists(SettingsFile) then
    begin
      ForceDirectories(DataDir);
      LangFile := DataDir + '\installer_lang.txt';
      if ActiveLanguage() = 'arabic' then
        LangCode := 'ar'
      else
        LangCode := 'en';
      SaveStringToFile(LangFile, LangCode, False);
    end;
  end;
end;
