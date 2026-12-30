#requires -Version 7.0
# 既存のインストールがない試験PCでのみ実行。ローカルの更新ファイルを使用。
param([string]$PreviousInstaller)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$dist = "$root\.local\dist"
$target = "$root\.local\test-$([guid]::NewGuid().ToString('N').Substring(0,8))"
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\stt-maimai_is1'
if ((Test-Path $reg) -or (Get-Process VoiceInputIME,Maimai -ErrorAction SilentlyContinue)) { throw '使用中またはインストール済みです。' }
if (!$PreviousInstaller) {
    $project = (Get-Item "$root\src\VoiceInputIme\*Host\*Host.csproj").FullName
    & "$root\scripts\invoke-dotnet-safe.ps1" -Command build -DotNetArguments @(
        $project,'-c','Release','-p:Version=0.3.0','--artifacts-path',"$root\.local\old")
    if ($LASTEXITCODE) { throw '旧バージョン試験用ビルド失敗' }
}
function Invoke-TestProgram($exe,$arguments,$expected=0) {
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Normal -PassThru -Wait
    if ($process.ExitCode -ne $expected) {
        Get-Content "$target\update-error.log" -ErrorAction SilentlyContinue
        throw "$exe $arguments exit=$($process.ExitCode)"
    }
}
$installArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS /TASKS=`"`" /DIR=`"$target`""
$setup = if ($PreviousInstaller) { (Resolve-Path -LiteralPath $PreviousInstaller).Path } else { "$dist\stt-maimai-Setup.exe" }
Invoke-TestProgram $setup $installArgs
try {
    $hostDll = "$target\VoiceInputIME.dll"
    $launcher = "$target\Maimai.exe"
    $current = (Get-FileHash "$root\.local\package\VoiceInputIME.dll").Hash
    $model = (Get-Item "$target\speech\Haas*.gguf").FullName
    $before = (Get-FileHash $model).Hash
    [IO.File]::WriteAllText("$target\update-source.txt","$dist\updates")
    if (!$PreviousInstaller) {
        & "$root\scripts\voice-input-ime\test-cpu-package.ps1" -App $target
        Invoke-TestProgram "$target\VoiceInputIME.exe" '--verify-install'
        if ((Get-FileHash $hostDll).Hash -ne $current) { throw '新規導入版の不一致' }
        Copy-Item "$root\.local\old\bin\Maimai.VoiceInputIme.Host\release_win-x64\VoiceInputIME.dll" $hostDll -Force
    }
    $old = (Get-FileHash $hostDll).Hash
    if ($old -eq $current) { throw '更新前後が同一です' }
    Write-Output "Installed $([Reflection.AssemblyName]::GetAssemblyName($hostDll).Version)"
    Invoke-TestProgram $launcher '--check-only'
    $pending = "$target\pending.pkg"
    $bytes = [IO.File]::ReadAllBytes($pending)
    $bytes[100] = $bytes[100] -bxor 1
    [IO.File]::WriteAllBytes($pending,$bytes)
    Invoke-TestProgram $launcher '--apply-only' 1
    if ((Get-FileHash $hostDll).Hash -ne $old) { throw '改変版を拒否できませんでした' }
    Invoke-TestProgram $launcher '--check-only'
    Rename-Item -LiteralPath "$target\speech\speech.dll" -NewName 'speech.test'
    try {
        Invoke-TestProgram $launcher '--apply-only' 1
        if ((Get-FileHash $hostDll).Hash -ne $old) { throw '復元失敗' }
    } finally { Rename-Item -LiteralPath "$target\speech\speech.test" -NewName 'speech.dll' }
    Invoke-TestProgram $launcher '--apply-only'
    Invoke-TestProgram $launcher '--check-only'
    if ((Get-FileHash $hostDll).Hash -ne $current -or (Test-Path $pending) -or
        (Get-FileHash $model).Hash -ne $before) { throw '更新後の照合に失敗しました' }
    Write-Output 'PASS install, signature rejection, rollback, update, no repeat, model unchanged'
    if ($PreviousInstaller) {
        Invoke-TestProgram "$dist\stt-maimai-Setup.exe" $installArgs
        & "$root\scripts\voice-input-ime\test-cpu-package.ps1" -App $target
        Invoke-TestProgram "$target\VoiceInputIME.exe" '--verify-install'
        Write-Output 'PASS in-place upgrade, old Vulkan and CLI removed'
    }
} finally {
    Invoke-TestProgram "$target\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    if ((Test-Path $reg) -or (Test-Path "$target\Maimai.exe")) { throw 'アンインストール失敗' }
    Write-Output 'PASS uninstall'
}
