# Builds a release into .\artifacts\<version>: standalone exe, portable zip, installer and SHA-256 checksums.
#   .\build.ps1                                  build and package
#   .\build.ps1 -Test                            also run all tests; they open windows and press keys on your desktop
#   .\build.ps1 -CertificateThumbprint <hash>    also sign with a code signing certificate from the user's store
param([switch]$Test, [string]$CertificateThumbprint, [string]$TimestampServer = 'http://timestamp.digicert.com')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Invoke-Step { param([string[]]$Arguments) & dotnet @Arguments; if ($LASTEXITCODE) { throw "dotnet $($Arguments[0]) failed" } }

function Publish-App {
    param([string]$Folder, [string[]]$Options = @())
    if (Test-Path $Folder) { Remove-Item $Folder -Recurse -Force }
    Invoke-Step (@('publish', 'src\PinTop', '-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:PublishSingleFile=true',
        '-p:DebugType=none', '-p:ContinuousIntegrationBuild=true', '-o', $Folder) + $Options)
}

function Add-Signature {
    param([string]$File)
    if (-not $CertificateThumbprint) { return }
    $certificate = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint"
    $result = Set-AuthenticodeSignature $File -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $TimestampServer
    if ($result.Status -ne 'Valid') { throw "Signing $File failed: $($result.StatusMessage)" }
}

$version = ([xml](Get-Content 'Directory.Build.props')).Project.PropertyGroup.Version
$out = Join-Path $PSScriptRoot "artifacts\$version"
$work = Join-Path $PSScriptRoot 'artifacts\work'
foreach ($folder in $out, $work) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
New-Item -ItemType Directory $out | Out-Null

if ($Test) {
    # Same source; only the single-instance name differs, so a PinTop that is already running is left alone.
    Publish-App "$work\test" @('-p:TestInstance=true')
    Invoke-Step @('build', 'tests\PinTop.Tests', '-c', 'Release')
    $tests = 'tests\PinTop.Tests\bin\Release\net10.0-windows\PinTop.Tests.exe'
    & $tests "$work\test\PinTop.exe"; if ($LASTEXITCODE) { throw 'Tests failed' }
    & $tests --security "$work\test\PinTop.exe"; if ($LASTEXITCODE) { throw 'Security tests failed' }
    # Never let output compiled for tests reach a release.
    foreach ($project in 'src\PinTop', 'src\PinTop.Core') { foreach ($folder in 'bin', 'obj') { Remove-Item "$project\$folder" -Recurse -Force } }
}

# Installer and portable version: WPF's native libraries sit beside the exe, so nothing is unpacked to the temp folder.
Publish-App "$work\app"
Add-Signature "$work\app\PinTop.exe"

# Standalone version: a single file, which has to unpack those libraries to %TEMP%\.net when it starts.
Publish-App "$work\single" @('-p:IncludeNativeLibrariesForSelfExtract=true')
Add-Signature "$work\single\PinTop.exe"
Copy-Item "$work\single\PinTop.exe" $out

# Portable: the marker file makes PinTop keep its settings beside the exe.
Copy-Item "$work\app" "$work\portable" -Recurse
Set-Content "$work\portable\PinTop.portable" 'Keeps PinTop settings in this folder. Delete to use the normal user settings.' -Encoding ascii
Compress-Archive "$work\portable\*" "$out\PinTop-Portable.zip" -Force

# From scratch: an incremental build can repackage files from an earlier build.
foreach ($folder in 'bin', 'obj') { if (Test-Path "installer\$folder") { Remove-Item "installer\$folder" -Recurse -Force } }
Invoke-Step @('build', 'installer\PinTop.Installer.wixproj', '-c', 'Release', "-p:AppDir=$work\app", '-o', "$work\installer")
Copy-Item "$work\installer\PinTop-Setup.msi" $out
Add-Signature "$out\PinTop-Setup.msi"

# Unpack the finished installer and make sure it holds exactly the files that were built.
$check = Join-Path $env:TEMP "PinTopCheck-$PID" # a short path, because Windows Installer fails on long ones
$unpack = Start-Process msiexec.exe -ArgumentList '/qn', '/a', "`"$out\PinTop-Setup.msi`"", "TARGETDIR=`"$check`"" -Wait -PassThru -WindowStyle Hidden
if ($unpack.ExitCode) { throw "Could not unpack the installer ($($unpack.ExitCode))" }
$built = Get-ChildItem "$work\app" -File | Get-FileHash | ForEach-Object { "$(Split-Path $_.Path -Leaf) $($_.Hash)" }
$packed = Get-ChildItem "$check\*\Programs\PinTop\*" -File | Get-FileHash | ForEach-Object { "$(Split-Path $_.Path -Leaf) $($_.Hash)" }
if (Compare-Object $built $packed) { throw 'The installer does not contain the files that were just built' }
Remove-Item $check -Recurse -Force
$testName = [Text.Encoding]::GetEncoding(28591).GetString([Text.Encoding]::Unicode.GetBytes('PinTopTest.'))
foreach ($exe in "$work\app\PinTop.exe", "$out\PinTop.exe") {
    if ([Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($exe)).Contains($testName)) { throw "$exe is a test build" }
}

Remove-Item $work -Recurse -Force
$sums = Get-ChildItem $out -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
[IO.File]::WriteAllText("$out\SHA256SUMS.txt", ($sums -join "`n") + "`n") # Unix line endings, so that sha256sum -c accepts it
Get-ChildItem $out -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
