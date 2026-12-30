#requires -Version 7.0
# インストール・ネットワーク・永続署名鍵を使わず、実際のランチャーを試す。
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$work = "$root/.local/update-test-$([guid]::NewGuid().ToString('N'))"
$feed = "$work/feed"
$target = "$work/app"
New-Item -ItemType Directory $feed,$target | Out-Null
function Build-TestApp([string]$file, [string]$output, [string]$version) {
    & "$root/scripts/invoke-dotnet-safe.ps1" -Command publish -DotNetArguments @(
        $file,'-c','Release','--no-self-contained','-p:DebugType=None',"-p:Version=$version",
        '--artifacts-path',"$work/build-$version",'-o',$output)
    if ($LASTEXITCODE) { throw "publish $file" }
}
function Invoke-LauncherTest([string]$mode,[int]$expected=0) {
    & dotnet "$target/Maimai.dll" $mode
    if ($LASTEXITCODE -ne $expected) { throw "$mode returned $LASTEXITCODE" }
}
& "$root/scripts/prepare-voice-input.ps1" -VerifyOnly
$project = (Get-Item "$root/src/VoiceInputIme/*Host/*Host.csproj").FullName
Build-TestApp $project $target '0.1.0'
Build-TestApp $project "$work/new" '0.2.0'
Build-TestApp "$PSScriptRoot/Launcher/Maimai.csproj" "$work/launcher" '1.0.0'
Copy-Item "$work/launcher/Maimai.*" $target
$signer = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    $data = [IO.File]::ReadAllBytes("$work/new/VoiceInputIME.dll")
    $signature = $signer.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256)
    [IO.File]::WriteAllBytes("$target/update.pub",$signer.ExportSubjectPublicKeyInfo())
} finally { $signer.Dispose() }
[IO.File]::WriteAllText("$target/update-source.txt",$feed)
[IO.File]::WriteAllText("$feed/latest.txt",'0.2.0.0')
$package = "$feed/VoiceInputIME-0.2.0.0.pkg"
$bytes = [byte[]]($signature + $data)
$bytes[100] = $bytes[100] -bxor 1
[IO.File]::WriteAllBytes($package,$bytes)
Invoke-LauncherTest '--check-only' 1
if (Test-Path "$target/pending.pkg") { throw 'Accepted invalid signature' }
[IO.File]::WriteAllBytes($package,[byte[]]($signature + $data))
Invoke-LauncherTest '--check-only'
if (!(Test-Path "$target/pending.pkg")) { throw 'No pending package' }
$old = (Get-FileHash "$target/VoiceInputIME.dll").Hash
Rename-Item "$target/speech/speech.dll" 'speech.test'
try {
    Invoke-LauncherTest '--apply-only' 1
    if ((Get-FileHash "$target/VoiceInputIME.dll").Hash -ne $old) { throw 'Rollback failed' }
} finally { Rename-Item "$target/speech/speech.test" 'speech.dll' }
Invoke-LauncherTest '--apply-only'
Invoke-LauncherTest '--check-only'
if ((Test-Path "$target/pending.pkg") -or (Get-FileHash "$target/VoiceInputIME.dll").Hash -ne
    (Get-FileHash "$work/new/VoiceInputIME.dll").Hash) { throw 'Update failed' }
Write-Output 'PASS signature rejection, rollback, update, no repeat'
