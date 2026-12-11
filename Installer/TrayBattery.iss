; TrayBattery Inno Setup 6 安裝程式腳本
; 使用方式：安裝 Inno Setup 6 後直接開啟本檔編譯（F9），或執行 Build-Installer.ps1

#define MyAppName "TrayBattery"
#ifndef MyAppVersion
  #define MyAppVersion "1.2.0"
#endif
#define MyAppPublisher "TrayBattery"
#define MyAppExeName "TrayBattery.exe"

[Setup]
AppId={{8A4E2F1B-9C3D-4E5A-B678-1234567890AB}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; 預設不要求系統管理員權限，直接安裝到目前使用者的 AppData\Local\Programs\TrayBattery
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline dialog
OutputDir=..\dist
OutputBaseFilename=TrayBattery-Setup-{#MyAppVersion}
SetupIconFile=..\Assets\TrayBattery.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName=TrayBattery 外設電量監控
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\TrayBattery_SingleInstance_Mutex
CloseApplications=yes
RestartApplications=no
MinVersion=10.0.17134

[Languages]
Name: "chinesetrad"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle=安裝 - %1
WelcomeLabel1=歡迎使用 [name] 安裝精靈
WelcomeLabel2=本精靈將在您的電腦上安裝 [name/ver]。%n%nTrayBattery 可隱藏於系統列右下角，免安裝外設官方驅動即可即時查看藍牙滑鼠、耳機、手把與 USB 外設電量。%n%n建議先關閉其他應用程式後再點擊「下一步」繼續。
ClickNext=點擊「下一步」繼續，或點擊「取消」離開安裝程式。
ButtonNext=下一步(&N) >
ButtonBack=< 上一步(&B)
ButtonInstall=安裝(&I)
ButtonCancel=取消
ButtonFinish=完成(&F)
SelectDirLabel3=安裝程式將把 [name] 安裝至下列資料夾。
SelectTasksLabel2=請選擇安裝 [name] 時要執行的附加工作，然後點擊「下一步」。
ReadyLabel1=安裝程式已準備好在您的電腦上安裝 [name]。
ReadyLabel2a=點擊「安裝」開始安裝；若要檢視或變更設定，請點擊「上一步」。
FinishedHeadingLabel=已完成 [name] 安裝
FinishedLabelNoIcons=已完成在您的電腦上安裝 [name]。
FinishedLabel=已完成在您的電腦上安裝 [name]。可透過開始功能表捷徑啟動程式。
ClickFinish=點擊「完成」關閉安裝精靈。

[CustomMessages]
chinesetrad.AdditionalIcons=建立圖示與啟動選項：

[Tasks]
Name: "autostart"; Description: "開機時自動啟動 {#MyAppName}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "desktopicon"; Description: "建立桌面捷徑"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\bin\Release\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TrayBattery"; ValueData: """{app}\{#MyAppExeName}"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即啟動 {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait skipifnotsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ConfigDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { 若使用者曾於程式設定內勾選開機自啟，解除安裝時一併清除登錄檔機碼 }
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'TrayBattery');

    ConfigDir := ExpandConstant('{userappdata}\TrayBattery');
    if DirExists(ConfigDir) and (not UninstallSilent) then
    begin
      if MsgBox('是否同時移除您的 TrayBattery 個人設定與自訂裝置清單？' + #13#10 + ConfigDir,
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(ConfigDir, True, True, True);
      end;
    end;
  end;
end;
