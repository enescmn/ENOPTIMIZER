<#
.SYNOPSIS
  Builds everything a release needs: installer, portable ZIP and checksum.txt.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\release.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\release.ps1 -Version 1.1.0 -CertThumbprint 0123...
.NOTES
  Without a certificate the files stay unsigned and the script says so. It never makes a self-signed certificate.
#>
param(
  [string]$Version = '',
  [string]$Out = '',
  [string]$CertThumbprint = $env:SIGN_CERT_THUMBPRINT,
  [string]$PfxPath = $env:SIGN_PFX_PATH,
  [string]$TimestampUrl = 'http://timestamp.digicert.com',
  [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$props = Join-Path $root 'Directory.Build.props'
if (-not $Version) { $Version = ([xml](Get-Content $props -Encoding UTF8 -Raw)).Project.PropertyGroup.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3: $Version" }
if (-not $Out) { $Out = Join-Path $root 'release' }
$dotnet = @("$HOME\.dotnet\dotnet.exe", 'dotnet') | Where-Object { Get-Command $_ -ErrorAction SilentlyContinue } | Select-Object -First 1
$iscc = @("$HOME\.innosetup6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", 'ISCC.exe') | Where-Object { Get-Command $_ -ErrorAction SilentlyContinue } | Select-Object -First 1
if (-not $dotnet) { throw '.NET 10 SDK was not found.' }
if (-not $iscc) { throw 'Inno Setup 6 was not found.' }
function Invoke-Step([string]$What, [scriptblock]$Do) { Write-Host "== $What"; & $Do | Out-Host; if ($LASTEXITCODE) { throw "$What failed with code $LASTEXITCODE" } }

# ---- signing: only with a real certificate ----
$signing = [bool]($CertThumbprint -or $PfxPath)
function Protect-File([string]$File) {
  if (-not $signing) { return }
  $tool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
  if (-not $tool) { $tool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName }
  if (-not $tool) { throw 'signtool.exe was not found (Windows SDK).' }
  $a = @('sign', '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256')
  if ($CertThumbprint) { $a += @('/sha1', $CertThumbprint) } else { $a += @('/f', $PfxPath); if ($env:SIGN_PFX_PASSWORD) { $a += @('/p', $env:SIGN_PFX_PASSWORD) } }
  & $tool @a $File | Out-Null; if ($LASTEXITCODE) { throw "Signing failed: $File" }
  if ((Get-AuthenticodeSignature $File).Status -ne 'Valid') { throw "The signature is not valid: $File" }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("eno-release-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work, $Out | Out-Null
try {
  Push-Location $root
  if (-not $SkipTests) { Invoke-Step 'Unit tests' { & $dotnet run --project tests/Enoptimizer.Tests -c Release -- unit } }
  $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:PublishSingleFile=true', '-p:DebugType=embedded', "-p:Version=$Version", '-nologo', '-clp:NoSummary')
  # Installed copy: native libraries sit beside the EXE in Program Files, where only administrators can write.
  Invoke-Step 'Publish for the installer' { & $dotnet publish src/Enoptimizer.App @common '-p:IncludeNativeLibrariesForSelfExtract=false' -o "$work\setup" }
  # Portable copy: one EXE, so the updater can swap a single file.
  Invoke-Step 'Publish portable' { & $dotnet publish src/Enoptimizer.App @common '-p:IncludeNativeLibrariesForSelfExtract=true' -o "$work\portable" }
  foreach ($k in 'setup', 'portable') {
    $exe = "$work\$k\ENOPTIMIZER.exe"; Protect-File $exe
    $p = Start-Process $exe '--selftest' -PassThru -WindowStyle Hidden; if (-not $p.WaitForExit(90000)) { $p.Kill(); throw "$k self test timed out" }; $p.WaitForExit()
    if ($p.ExitCode) { throw "$k self test failed: $($p.ExitCode)" }; Write-Host "== Self test passed: $k"
  }
  $setupName = "ENOPTIMIZER-Setup-$Version.exe"; $zipName = "ENOPTIMIZER-Portable-$Version.zip"
  Invoke-Step 'Installer' { & $iscc /Qp "/DAppVersion=$Version" "/DSource=$work\setup" "/DOut=$Out" installer\ENOPTIMIZER.iss }
  Protect-File "$Out\$setupName"
  Set-Content "$work\portable\portable.flag" 'Settings and data stay in the "data" folder next to ENOPTIMIZER.exe.' -Encoding ASCII
  Copy-Item THIRD-PARTY-NOTICES.txt "$work\portable"
  Remove-Item "$Out\$zipName" -ErrorAction SilentlyContinue
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [IO.Compression.ZipFile]::CreateFromDirectory("$work\portable", "$Out\$zipName", [IO.Compression.CompressionLevel]::Optimal, $false)
  $sums = foreach ($n in $setupName, $zipName) { '{0}  {1}' -f (Get-FileHash "$Out\$n" -Algorithm SHA256).Hash.ToLowerInvariant(), $n }
  [IO.File]::WriteAllText("$Out\checksum.txt", ($sums -join "`n") + "`n")
  Write-Host ''; Get-ChildItem $Out | Where-Object { $_.Name -match [regex]::Escape($Version) -or $_.Name -eq 'checksum.txt' } | Format-Table Name, Length -AutoSize | Out-Host
  Write-Host ($sums -join "`n")
  if ($signing) { Write-Host 'Signed with the given certificate.' } else { Write-Warning 'UNSIGNED: no code signing certificate was given. Windows SmartScreen will warn users.' }
}
finally { Pop-Location; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
