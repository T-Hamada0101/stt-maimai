#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}$')]
    [string]$Repository = 'T-Hamada0101/stt-maimai',
    [string]$Compiler = "$PSScriptRoot\..\.local\inno\ISCC.exe",
    [switch]$InitializeKey,
    [switch]$UpdateOnly
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
if (!$UpdateOnly -and (!$Repository -or $Repository -eq 'OWNER/REPO')) { throw 'Specify -Repository owner/repo' }
$keyName = 'stt-maimai-public-update-v1'
if (![Security.Cryptography.CngKey]::Exists($keyName)) {
    if (!$InitializeKey) { throw '署名鍵がありません。初回の配布元でのみ -InitializeKey を指定してください。' }
    $params = [Security.Cryptography.CngKeyCreationParameters]::new()
    $params.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
    $params.KeyUsage = [Security.Cryptography.CngKeyUsages]::Signing
    [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$keyName,$params).Dispose()
}
$key = [Security.Cryptography.CngKey]::Open($keyName)
$signer = [Security.Cryptography.ECDsaCng]::new($key)
$package = "$root\.local\package"
$dist = "$root\.local\dist"
$launcher = "$root\.local\launcher"
$project = "$root\src\VoiceInputIme\Maimai.VoiceInputIme.Host\Maimai.VoiceInputIme.Host.csproj"
function Publish-MaimaiProject($file,$dir) {
    & "$root\scripts\invoke-dotnet-safe.ps1" -Command publish -DotNetArguments @(
        $file,'-c','Release','-r','win-x64','--self-contained','-o',$dir,'-p:DebugType=None')
    if ($LASTEXITCODE) { throw "publish failed $file" }
}
try {
    & "$root\scripts\prepare-voice-input.ps1" -VerifyOnly
    if (Test-Path -LiteralPath $package) {
        if ((Get-Item -LiteralPath $package).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected package link' }
        Remove-Item -LiteralPath $package -Recurse -Force
    }
    Publish-MaimaiProject $project $package
    & "$root\scripts\voice-input-ime\test-cpu-package.ps1" -App $package
    $dll = "$package\VoiceInputIME.dll"
    $version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString()
    $data = [IO.File]::ReadAllBytes($dll)
    $signature = $signer.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256)
    $feed = "$dist\updates"
    New-Item -ItemType Directory -Force $feed | Out-Null
    [IO.File]::WriteAllBytes("$feed\VoiceInputIME-$version.pkg", [byte[]]($signature + $data))
    [IO.File]::WriteAllText("$feed\latest.txt",$version)
    if ($UpdateOnly) { return }
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME\.nuget\packages" }
    foreach ($fx in (Get-Content "$package\VoiceInputIME.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks) {
        $dir = "$cache\$($fx.name).Runtime.win-x64\$($fx.version)"
        foreach ($notice in Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)') {
            Copy-Item -LiteralPath $notice.FullName -Destination "$package\$($fx.name)-$($notice.Name)"
        }
    }
    Publish-MaimaiProject "$PSScriptRoot\Launcher\Maimai.csproj" $launcher
    foreach ($name in 'Maimai.exe','Maimai.dll','Maimai.deps.json','Maimai.runtimeconfig.json') {
        Copy-Item -LiteralPath "$launcher\$name" -Destination $package
    }
    [IO.File]::WriteAllBytes("$package\update.pub",$signer.ExportSubjectPublicKeyInfo())
    [IO.File]::WriteAllText("$package\update-source.txt",$Repository)
    & $Compiler /Qp "/DAppVersion=$version" "$PSScriptRoot\setup.iss"
    if ($LASTEXITCODE) { throw 'ISCC failed' }
} finally {
    $signer.Dispose()
    $key.Dispose()
}
