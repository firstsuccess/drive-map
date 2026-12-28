[CmdletBinding()]
param(
    [string] $Dotnet = 'dotnet',
    [string] $Iscc = "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    [Parameter(Mandatory)][string] $RcloneDirectory,
    [Parameter(Mandatory)][string] $RcloneNotices,
    [string] $WinFspDirectory = '.tools/winfsp',
    [switch] $SkipPublish
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
Push-Location $repo
try {
    $RcloneDirectory = (Resolve-Path $RcloneDirectory).Path
    $RcloneNotices = (Resolve-Path $RcloneNotices).Path
    if (!(Test-Path "$RcloneDirectory\rclone.exe") -or !(Test-Path "$RcloneNotices\rclone-COPYING.txt")) {
        throw 'Provide the verified rclone 1.76.1 release directory and its collected notices.'
    }
    $dist = Join-Path $repo 'dist'
    $build = Join-Path $repo '.tools/publish'
    $name = 'MonjaDriveMapper-1.3.3-x64'
    $WinFspDirectory = (Resolve-Path $WinFspDirectory).Path
    $msi = Join-Path $WinFspDirectory 'winfsp.msi'
    $expectedHash = '36ce01f9eedbbe6842b7fb4bedc79d7d4f71983e8aceb6877b46a07b331c7e19'
    if ((Get-FileHash $msi).Hash -ne $expectedHash -or (Get-AuthenticodeSignature $msi).Status -ne 'Valid') {
        throw 'WinFsp 2.2.26323 MSI signature or release digest verification failed.'
    }
    $release = Join-Path $dist $name
    New-Item -ItemType Directory -Force $dist,$build,$release | Out-Null
    if (!$SkipPublish) {
        $publishArgs = @('publish','src/MonjaDriveMapper.csproj','-c','Release','-r','win-x64',
            '--self-contained','true','-p:RuntimeFrameworkVersion=10.0.16',
            '-p:RestoreSources=https://api.nuget.org/v3/index.json','-o',$build,'--disable-build-servers')
        & $Dotnet @publishArgs
        if ($LASTEXITCODE) { throw 'dotnet publish failed.' }
    }
    if (!(Test-Path "$build\MonjaDriveMapper.exe") -or !(Test-Path "$build\coreclr.dll")) {
        throw 'No self-contained Windows x64 publish output.'
    }
    Get-ChildItem $build -Exclude '*.pdb' | Copy-Item -Destination $release -Recurse -Force
    $sdkHome = Split-Path (Get-Command $Dotnet).Source
    Copy-Item "$sdkHome\ThirdPartyNotices.txt" "$release\DOTNET-THIRD-PARTY-NOTICES.txt"
    Copy-Item "$sdkHome\LICENSE.txt" "$release\DOTNET-LICENSE.txt"
    Copy-Item README.md,LICENSE,THIRD-PARTY-NOTICES.txt,docs/Verification.md $release -Force
    $engine = Join-Path $release 'rclone'
    New-Item -ItemType Directory -Force $engine | Out-Null
    Copy-Item "$RcloneDirectory\rclone.exe","$RcloneDirectory\README.txt","$RcloneDirectory\git-log.txt" $engine -Force
    $licenseDir = Join-Path $engine 'licenses'
    New-Item -ItemType Directory -Force $licenseDir | Out-Null
    Get-ChildItem $RcloneNotices | Copy-Item -Destination $licenseDir -Recurse -Force
    $winfsp = Join-Path $release 'winfsp'
    New-Item -ItemType Directory -Force $winfsp | Out-Null
    Copy-Item "$WinFspDirectory\License.txt","$WinFspDirectory\winfsp-v2.2-source.zip" $winfsp -Force
    & $Iscc /Qp "/DPublishDir=$release" "/DWinFspMsi=$msi" 'installer\MonjaDriveMapper.iss'
    if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
    Copy-Item $msi "$winfsp\winfsp.msi" -Force
    $zip = Join-Path $dist "$name.zip"
    if (Test-Path $zip) { Remove-Item -LiteralPath $zip }
    & tar.exe -a -cf $zip -C $dist $name
    if ($LASTEXITCODE) { throw 'ZIP creation failed.' }
    Get-FileHash (Join-Path $dist 'MonjaDriveMapper-Setup-1.3.3-x64.exe'),$zip
}
finally { Pop-Location }
