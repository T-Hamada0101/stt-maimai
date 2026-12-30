#requires -Version 7.0
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$work = Join-Path $root '.local/tmp/voice-input-ime'
$output = Join-Path $work 'app'
$exe = Join-Path $output 'VoiceInputIME.exe'
if (Get-Process -Name VoiceInputIME -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'この試作版が動作中です。カプセルかトレイの右クリックで「完全終了」を選んでから実行してください。'
}

# 認識資産のハッシュを検証する。未準備なら取得せず停止する。
& (Join-Path $root 'scripts/prepare-voice-input.ps1') -VerifyOnly
$project = Join-Path $root 'src/VoiceInputIme/Maimai.VoiceInputIme.Host/Maimai.VoiceInputIme.Host.csproj'
& (Join-Path $root 'scripts/invoke-dotnet-safe.ps1') -Command publish -DotNetArguments @(
    $project, '-c', 'Release', '--no-self-contained',
    '--artifacts-path', (Join-Path $work 'obj-host'), '-o', $output,
    '-p:MaimaiUseSharedPlaywrightNode=false'
)
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw '音声入力IMEのビルドに失敗しました。'
}
& "$PSScriptRoot/test-cpu-package.ps1" -App $output
Write-Output "音声入力IMEの起動先 $exe"
