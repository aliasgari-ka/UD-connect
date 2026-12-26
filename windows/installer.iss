#ifndef AppVersion
  #define AppVersion "0.3.14"
#endif

[Setup]
AppId={{2BE80C8B-43A6-4C23-AC3A-3EA1089C6E20}
AppName=UD connect
AppVersion={#AppVersion}
AppPublisher=UnlimitedDev
DefaultDirName={autopf}\UnlimitedDev Connect
DefaultGroupName=UD connect
UsePreviousGroup=no
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x86compatible and not arm64
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=6.1sp1
UninstallDisplayIcon={app}\UnlimitedDevConnect.exe
OutputDir=dist
OutputBaseFilename=UD connect
SetupIconFile=assets\UD-connect.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "persian"; MessagesFile: ".build\Farsi.isl"

[CustomMessages]
english.RepairFramework=Windows does not report the built-in .NET Framework 4.6 runtime. Repair Windows and run Setup again.
persian.RepairFramework=ویندوز پیش‌نیاز دات‌نت را پیدا نکرد. پس از تعمیر ویندوز، نصب‌کننده را دوباره اجرا کنید.
english.InstallingFramework=Installing Microsoft .NET Framework. This can take a few minutes.
persian.InstallingFramework=در حال نصب پیش‌نیاز دات‌نت مایکروسافت. این مرحله ممکن است چند دقیقه طول بکشد.
english.FrameworkLaunchError=Microsoft .NET Framework installer could not start. Windows error %1.
persian.FrameworkLaunchError=نصب‌کنندهٔ دات‌نت اجرا نشد. کد خطای ویندوز %1 است.
english.FrameworkRestart=Restart Windows to finish installing Microsoft .NET Framework, then run Setup again.
persian.FrameworkRestart=برای تکمیل نصب دات‌نت، ویندوز را راه‌اندازی مجدد کنید و نصب‌کننده را دوباره اجرا کنید.
english.FrameworkInstallError=Microsoft .NET Framework did not install. Exit code %1.
persian.FrameworkInstallError=پیش‌نیاز دات‌نت نصب نشد. کد خروج %1 است.
english.FrameworkWin7Updates=On Windows 7 SP1, install Windows updates KB4490628 and KB4474419, then restart.
persian.FrameworkWin7Updates=در ویندوز ۷ سرویس‌پک ۱، به‌روزرسانی‌های KB4490628 و KB4474419 را نصب و ویندوز را راه‌اندازی مجدد کنید.
english.FrameworkWin81Update=On Windows 8.1, install Windows update KB2919355, then restart.
persian.FrameworkWin81Update=در ویندوز ۸٫۱، به‌روزرسانی KB2919355 را نصب و ویندوز را راه‌اندازی مجدد کنید.

[Files]
Source: "assets\Vazirmatn-Regular.ttf"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: "assets\Vazirmatn-Bold.ttf"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: "assets\Vazirmatn-OFL.txt"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: ".build\net46.exe"; Flags: dontcopy noencryption solidbreak
Source: ".build\net48.exe"; Flags: dontcopy noencryption solidbreak
Source: ".build\UnlimitedDevConnect.exe"; DestDir: "{app}"; Flags: ignoreversion solidbreak
Source: "UnlimitedDevConnect.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: ".build\package-32\xray.exe"; DestDir: "{app}\core"; Check: not Is64BitInstallMode; Flags: ignoreversion
Source: ".build\package-64\xray.exe"; DestDir: "{app}\core"; Check: Is64BitInstallMode; Flags: ignoreversion
Source: ".build\package-64\LICENSE"; DestDir: "{app}\core"; DestName: "LICENSE-Xray.txt"; Flags: ignoreversion
Source: ".build\package-64\geoip.dat"; DestDir: "{app}\core"; Flags: ignoreversion
Source: "Xray-SOURCE.txt"; DestDir: "{app}\core"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{commonprograms}\UnlimitedDev Connect\UnlimitedDev Connect.lnk"
Type: dirifempty; Name: "{commonprograms}\UnlimitedDev Connect"

[Icons]
Name: "{group}\UD connect"; Filename: "{app}\UnlimitedDevConnect.exe"; WorkingDir: "{app}"
Name: "{commondesktop}\UD connect"; Filename: "{app}\UnlimitedDevConnect.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\UnlimitedDevConnect.exe"; WorkingDir: "{app}"; Flags: nowait runasoriginaluser; Check: IsAppUpdate

[Code]
const
  FrameworkKey = 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full';
  FrameworkRelease46 = 393295;

var
  RuntimeNeedsRestart: Boolean;

function IsAppUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UDUPDATE|0}') = '1';
end;

function HasFramework: Boolean;
var
  Release: Cardinal;
begin
  Release := 0;
  if IsWin64 then
    Result := RegQueryDWordValue(HKLM64, FrameworkKey, 'Release', Release)
  else
    Result := RegQueryDWordValue(HKLM32, FrameworkKey, 'Release', Release);
  Result := Result and (Release >= FrameworkRelease46);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Windows: TWindowsVersion;
  RuntimeName: String;
  RuntimePath: String;
  ExitCode: Integer;
begin
  Result := '';
  if HasFramework then
    exit;

  GetWindowsVersionEx(Windows);
  if (Windows.Major = 6) and (Windows.Minor = 2) then
    RuntimeName := 'net46.exe'
  else if (Windows.Major = 6) or ((Windows.Major = 10) and (Windows.Build >= 14393)) then
    RuntimeName := 'net48.exe'
  else begin
    Result := CustomMessage('RepairFramework');
    exit;
  end;

  WizardForm.PreparingLabel.Caption := CustomMessage('InstallingFramework');
  WizardForm.PreparingLabel.Visible := True;
  ExtractTemporaryFile(RuntimeName);
  RuntimePath := ExpandConstant('{tmp}\') + RuntimeName;
  if not Exec(RuntimePath, '/q /norestart', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, ExitCode) then begin
    Result := FmtMessage(CustomMessage('FrameworkLaunchError'), [IntToStr(ExitCode)]);
    exit;
  end;

  if (ExitCode = 3010) or (ExitCode = 1641) then begin
    RuntimeNeedsRestart := True;
    if not HasFramework then begin
      NeedsRestart := True;
      Result := CustomMessage('FrameworkRestart');
    end;
  end else if (ExitCode <> 0) or not HasFramework then begin
    Result := FmtMessage(CustomMessage('FrameworkInstallError'), [IntToStr(ExitCode)]);
    if (Windows.Major = 6) and (Windows.Minor = 1) then
      Result := Result + #13#10 + CustomMessage('FrameworkWin7Updates')
    else if (Windows.Major = 6) and (Windows.Minor = 3) then
      Result := Result + #13#10 + CustomMessage('FrameworkWin81Update');
  end;
end;

function NeedRestart: Boolean;
begin
  Result := RuntimeNeedsRestart;
end;
