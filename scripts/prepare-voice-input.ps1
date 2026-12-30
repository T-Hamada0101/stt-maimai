#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$Download,
    [switch]$IncludeComparison,
    [switch]$IncludeVulkan,
    [switch]$VerifyOnly
)
# 通常版はCPU資産のみ。Vulkanと外部CLIは比較実験用。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = Split-Path -Parent $PSScriptRoot
$lock = Get-Content (Join-Path $repo 'src/Desktop/Maimai.Desktop.VoiceInput/speech.lock.json') -Raw | ConvertFrom-Json -AsHashtable
$source = Join-Path $repo '.local/sources/voice-input'
$target = Join-Path $repo ".local/tools/voice-input/$($lock.version)/runtime"
$staging = Join-Path $repo '.local/tmp/voice-input'
if (!$VerifyOnly) {
    New-Item -ItemType Directory -Path $source,$target,$staging -Force | Out-Null
}

function Assert-VoiceHash([string]$Path, [string]$Sha256) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf) -or (Get-FileHash -LiteralPath $Path).Hash -ne $Sha256) {
        throw "音声資産の不足またはSHA-256不一致: $Path"
    }
}

function Get-VoiceSource([string]$File, [string]$Url, [string]$Hash) {
    $path = Join-Path $source $File
    if (!(Test-Path -LiteralPath $path)) {
        if (!$Download) { throw "未取得です。-Download を指定してください: $File" }
        $part = Join-Path $staging "$File.part"
        Invoke-WebRequest $Url -OutFile $part -MaximumRetryCount 2
        Assert-VoiceHash $part $Hash
        Move-Item -LiteralPath $part -Destination $path
    }
    Assert-VoiceHash $path $Hash
    return $path
}

$raw = "https://raw.githubusercontent.com/nyosegawa/speech.cpp/v$($lock.version)"
$licenses = @{
    'nyosegawa-LICENSE' = @("$raw/LICENSE", '688f8aca0abe167966d277ed00bd594a5a51b028a4fbc1516ff9de7ef05c521a')
    'ggml-LICENSE' = @('https://raw.githubusercontent.com/ggml-org/ggml/2e0321200c448d94b3528ff69e432125967a8430/LICENSE', '94f29bbed6a22c35b992c5c6ebf0e7c92f13b836b90f36f461c9cf2f0f1d010d')
    'cpp-httplib-LICENSE' = @("$raw/vendor/cpp-httplib/LICENSE", '4b45cbe16d7b71b89ae6127e26e0d90a029198ca5e958ad8e3d0b8bbed364d8b')
    'miniaudio-LICENSE' = @("$raw/vendor/miniaudio/LICENSE", 'bde09ed161fef45da2194cba70601aab33ca6fdfe6eed2e3d95efd15b48561f9')
    'snakers4-LICENSE' = @('https://raw.githubusercontent.com/snakers4/silero-vad/v6.2/LICENSE', '2e63e9a38b6e8fc0c7bc37ce174caca1862870856c6daf5697cfb785e925520b')
    'licenses-LICENSE-2.0.txt' = @('https://www.apache.org/licenses/LICENSE-2.0.txt', 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30')
}
$haas = 'https://huggingface.co/sakasegawa/Haas-ja-v1.0-GGUF/resolve/8cd7a68b89e6e602a8dbad980d0e048cdd998169'
$vad = 'https://huggingface.co/sakasegawa/silero-vad-GGUF/resolve/7fcb7aa2a70c312f8579fc987b3e1cdecf9321ca'
if (!$VerifyOnly) {
    $name = "speech-$($lock.version)-windows-x64-vulkan.zip"
    $zip = Get-VoiceSource $name "https://github.com/nyosegawa/speech.cpp/releases/download/v$($lock.version)/$name" $lock.archiveSha256
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $extract = @($lock.binaries.Keys)
        if ($IncludeVulkan) { $extract += $lock.comparisonBinaries.Keys }
        foreach ($file in $extract) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($file), (Join-Path $target $file), $true)
        }
    } finally { $archive.Dispose() }

    foreach ($file in $lock.models.Keys) {
        # 同じ固定版を再取得・上書きしない。ハードリンクで領域を共有している場合も、
        # 既存ファイルへ直接書き込むと稼働中の別配置にまで影響する。
        $destination = Join-Path $target $file
        if ((Test-Path -LiteralPath $destination -PathType Leaf) -and
            (Get-FileHash -LiteralPath $destination).Hash -eq $lock.models[$file]) { continue }
        $base = if ($file -like 'Haas*') { $haas } else { $vad }
        $from = Get-VoiceSource $file "$base/$file" $lock.models[$file]
        $part = Join-Path $staging "$file.installing"
        Copy-Item -LiteralPath $from -Destination $part -Force
        Assert-VoiceHash $part $lock.models[$file]
        [IO.File]::Move($part, $destination, $true)
    }
    foreach ($file in $licenses.Keys) {
        $from = Get-VoiceSource $file $licenses[$file][0] $licenses[$file][1]
        Copy-Item -LiteralPath $from -Destination $target -Force
    }
}
foreach ($file in $licenses.Keys) { Assert-VoiceHash (Join-Path $target $file) $licenses[$file][1] }
foreach ($group in $lock.binaries,$lock.models) {
    foreach ($file in $group.Keys) { Assert-VoiceHash (Join-Path $target $file) $group[$file] }
}
$optionalCount = 0
foreach ($file in $lock.comparisonBinaries.Keys) {
    $path = Join-Path $target $file
    if ($IncludeVulkan -or (Test-Path -LiteralPath $path)) {
        Assert-VoiceHash $path $lock.comparisonBinaries[$file]
        $optionalCount++
    }
}
if (@(Get-ChildItem -LiteralPath $target -Force).Count -ne ($licenses.Count + $lock.binaries.Count + $lock.models.Count + $optionalCount)) {
    throw "音声実行フォルダーに未定義のファイルがあります: $target"
}
# 比較用モデルは配布物の外に隔離する。
if ($IncludeComparison) {
    foreach ($file in $lock.comparisons.Keys) {
        if ($VerifyOnly) { Assert-VoiceHash (Join-Path $source $file) $lock.comparisons[$file] }
        else { $null = Get-VoiceSource $file "$haas/$file" $lock.comparisons[$file] }
    }
}
Write-Host "Verified speech.cpp $($lock.version) / Haas Q4_K / Silero VAD: $target"
