[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.3.14',
    [switch]$AppOnly
)

$ErrorActionPreference = 'Stop'
$stage = Join-Path $PSScriptRoot '.build'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $stage, $dist -Force | Out-Null

function Get-VerifiedDownload {
    param([string]$Url, [string]$Name, [string]$Sha256, [string]$Signer)

    $path = Join-Path $stage $Name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path).Hash -ne $Sha256) {
        $partial = Join-Path $stage ($Name + '.download')
        try {
            & curl.exe --fail --silent --show-error --location --proto '=https' --proto-redir '=https' `
                --max-time 300 --output $partial $Url
            if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $partial).Hash -ne $Sha256) {
                throw "Could not verify $Name."
            }
            Move-Item -LiteralPath $partial -Destination $path -Force
        }
        finally {
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force }
        }
    }
    if ($Signer) { Assert-TrustedSigner $path $Signer }
    return $path
}

function Assert-TrustedSigner {
    param([string]$Path, [string]$Signer)

    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -ne $Signer) {
        throw "Could not verify publisher '$Signer' for $Path."
    }
}

# Compile against the .NET 4.6 API surface so newer APIs fail the build before distribution.
$frameworkPackage = Get-VerifiedDownload `
    'https://api.nuget.org/v3-flatcontainer/microsoft.netframework.referenceassemblies.net46/1.0.3/microsoft.netframework.referenceassemblies.net46.1.0.3.nupkg' `
    'net46reference.zip' 'DCBB79BB3868DBFBB64C643116FAA63D888EE9ECCBA0C4E965E9992ED7C4E35D'
$referencePackage = Join-Path $stage 'net46reference'
Expand-Archive -LiteralPath $frameworkPackage -DestinationPath $referencePackage -Force
$referenceDir = Join-Path $referencePackage 'build/.NETFramework/v4.6'
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$libraries = @(
    'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.IO.Compression', 'System.Management', 'System.Net.Http',
    'System.Security', 'System.ServiceProcess', 'System.Web', 'System.Web.Extensions', 'System.Windows.Forms', 'System.Xml', 'System.Xaml', 'WindowsBase', 'PresentationCore', 'PresentationFramework'
)
$references = $libraries | ForEach-Object { '/reference:' + (Join-Path $referenceDir ($_ + '.dll')) }
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName
$appPath = Join-Path $stage 'UnlimitedDevConnect.exe'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$versionFile = Join-Path $stage 'Version.cs'
Set-Content -LiteralPath $versionFile -Encoding Ascii -Value @"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
[assembly: System.Reflection.AssemblyProduct("UD connect")]
[assembly: System.Reflection.AssemblyTitle("UD connect")]
"@
& $csc /nologo /noconfig /nostdlib /codepage:65001 /langversion:5 /platform:anycpu /target:winexe /optimize+ `
    "/resource:$PSScriptRoot\Dashboard.xaml,Dashboard.xaml" "/resource:$PSScriptRoot\assets\flags80.zip,flags80.zip" "/win32icon:$PSScriptRoot\assets\UD-connect.ico" "/win32manifest:$manifest" "/out:$appPath" $references $versionFile $sources
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets') -Destination $stage -Recurse -Force
if ($AppOnly) { return }

$xrayRelease = 'https://github.com/XTLS/Xray-core/releases/download/v26.12.22'
$archiveHashes = @{
    '32' = '5C17B33CEBEC665ACF2615C3A4084B2899A67B2E0AA25156AB746C5F709F47F7'
    '64' = '9A27BEB0BED3513A8384B2CF9377A9260D957A64E4C9EA2212BEF07839DB2CC8'
}
foreach ($arch in @('32', '64')) {
    $name = "Xray-win7-$arch.zip"
    $archive = Get-VerifiedDownload "$xrayRelease/$name" $name $archiveHashes[$arch]
    Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $stage "package-$arch") -Force
}

$null = Get-VerifiedDownload `
    'https://download.microsoft.com/download/C/3/A/C3A5200B-D33C-47E9-9D70-2F7C65DAAD94/NDP46-KB3045557-x86-x64-AllOS-ENU.exe' `
    'net46.exe' 'B21D33135E67E3486B154B11F7961D8E1CFD7A603267FB60FEBB4A6FEAB5CF87' 'Microsoft Corporation'
$null = Get-VerifiedDownload `
    'https://go.microsoft.com/fwlink/?linkid=2088631' `
    'net48.exe' '0A3A390C47E639D0F7FC65B21195FEE6B7F65B066F80F70C60FAB191D14B7E40' 'Microsoft Corporation'

$innoInstaller = Get-VerifiedDownload `
    'https://github.com/jrsoftware/issrc/releases/download/is-6_4_3/innosetup-6.4.3.exe' `
    'innosetup-6.4.3.exe' 'F3C42116542C4CC57263C5BA6C4FEABFC49FE771F2F98A79D2F7628B8762723B' 'Pyrsys B.V.'
$null = Get-VerifiedDownload `
    'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_4_3/Files/Languages/Unofficial/Farsi.isl' `
    'Farsi.isl' 'F33BB7C5BE73D85515E5305ACAFBF3EB1A09F3A0E3D6D583CD541EFD6345A977'
$innoDir = Join-Path $stage 'inno'
$inno = Join-Path $innoDir 'ISCC.exe'
if (!(Test-Path -LiteralPath $inno -PathType Leaf)) {
    $install = Start-Process -FilePath $innoInstaller -ArgumentList @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/PORTABLE=1', '/NOICONS', ('/DIR="' + $innoDir + '"')
    ) -WindowStyle Hidden -Wait -PassThru
    if ($install.ExitCode -ne 0) { throw 'Could not unpack the Inno Setup compiler.' }
}
Assert-TrustedSigner $inno 'Pyrsys B.V.'
& $inno /Qp "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'installer.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }

$setup = Join-Path $dist 'UD connect.exe'
$setupHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $dist 'UD connect.sha256') -Value "$setupHash  UD connect.exe" -Encoding Ascii
Write-Output "$setupHash  $setup"
