#requires -Version 7.0
param([Parameter(Mandatory)][string]$App)
$ErrorActionPreference = 'Stop'
$lock = Get-Content "$PSScriptRoot/../../src/Desktop/Maimai.Desktop.VoiceInput/speech.lock.json" -Raw | ConvertFrom-Json -AsHashtable
$speech = (Resolve-Path -LiteralPath (Join-Path $App 'speech')).Path
foreach ($group in $lock.binaries, $lock.models) {
    foreach ($name in $group.Keys) {
        if ((Get-FileHash -LiteralPath (Join-Path $speech $name)).Hash -ne $group[$name]) {
            throw "同梱ファイルの不一致 $name"
        }
    }
}
foreach ($file in Get-ChildItem -LiteralPath $speech -Recurse -File -Force) {
    if ($file.Name -like '*LICENSE*' -and $file.Extension -notin '.dll','.exe') { continue }
    if ($file.DirectoryName -ne $speech -or !($lock.binaries.Contains($file.Name) -or $lock.models.Contains($file.Name))) {
        throw "CPU版に不要なファイルがあります $($file.FullName)"
    }
}
Write-Host "CPU版の音声資産を確認しました $speech"
