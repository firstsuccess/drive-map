param(
    [Parameter(Mandatory)][ValidateSet('capture', 'restore')][string] $Action,
    [Parameter(Mandatory)][string] $AppPath,
    [string] $RegistryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run',
    [string] $DataDirectory = (Join-Path $env:LOCALAPPDATA 'MonjaDriveMapper'),
    [ValidateSet('true', 'false')][string] $ExistingInstall = 'false'
)
$ErrorActionPreference = 'Stop'
$marker = Join-Path $DataDirectory 'startup-install-state.json'
$name = 'MonjaDriveMapper'
if ($Action -eq 'capture') {
    $value = (Get-ItemProperty -LiteralPath $RegistryPath -Name $name -ErrorAction SilentlyContinue).$name
    if (Test-Path -LiteralPath $marker) {
        $previous = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
        if ($previous.Enabled -isnot [bool]) { throw 'Invalid startup state.' }
        if ($null -eq $value) { exit 0 }
    }
    $enabled = if ($null -ne $value) { $true }
        elseif ($ExistingInstall -eq 'true' -or (Test-Path -LiteralPath (Join-Path $DataDirectory 'settings.json'))) { $false }
        else { $true }
    New-Item -ItemType Directory -Path $DataDirectory -Force | Out-Null
    $temp = "$marker.tmp"
    [IO.File]::WriteAllText($temp, (@{ Enabled = $enabled } | ConvertTo-Json -Compress))
    Move-Item -LiteralPath $temp -Destination $marker -Force
    exit 0
}
if (!(Test-Path -LiteralPath $marker)) { throw 'Startup state was not captured.' }
$state = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
if ($state.Enabled -isnot [bool]) { throw 'Invalid startup state.' }
if ($state.Enabled) {
    if (!(Test-Path -LiteralPath $AppPath)) { throw 'Application executable is unavailable.' }
    New-Item -Path $RegistryPath -Force | Out-Null
    Set-ItemProperty -LiteralPath $RegistryPath -Name $name -Value ('"' + $AppPath + '" --logon') -Type String
}
else {
    Remove-ItemProperty -LiteralPath $RegistryPath -Name $name -ErrorAction SilentlyContinue
}
Remove-Item -LiteralPath $marker
