#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = "Invoke")]
param(
    [Parameter(Mandatory, Position = 0, ParameterSetName = "Invoke")]
    [ValidateSet("build", "test", "publish", "run")]
    [string]$Command,

    [Parameter(Position = 1, ValueFromRemainingArguments = $true, ParameterSetName = "Invoke")]
    [string[]]$DotNetArguments = @(),

    [Parameter(ParameterSetName = "Invoke")]
    [switch]$ReuseTestOutput,

    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),

    [ValidateRange(1, 3600)]
    [int]$MutexTimeoutSeconds = 300,

    [Parameter(Mandatory, ParameterSetName = "SelfTest")]
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$modulePath = Join-Path $PSScriptRoot "MaimaiDotNetBuildHygiene.psm1"
Import-Module $modulePath -Force

function Invoke-SelfTest {
    $repoA = "C:\work\Maimai"
    $repoB = "C:\work\Maimai-copy"
    $nameA1 = Get-MaimaiDotNetBuildMutexName -RepoRoot $repoA
    $nameA2 = Get-MaimaiDotNetBuildMutexName -RepoRoot ($repoA + "\")
    $nameB = Get-MaimaiDotNetBuildMutexName -RepoRoot $repoB

    if ($nameA1 -ne $nameA2 -or $nameA1 -eq $nameB) {
        throw "SelfTest failed: Mutex名の正規化または分離が不正です。"
    }

    $arguments = @(Get-MaimaiSafeDotNetArguments `
        -Command test `
        -DotNetArguments @("sample.csproj", "--", "--filter", "Category=Unit"))
    $separatorIndex = [Array]::IndexOf($arguments, "--")
    foreach ($required in @("--disable-build-servers", "-m:1", "-nr:false", "-p:UseSharedCompilation=false")) {
        $requiredIndex = [Array]::IndexOf($arguments, $required)
        if ($requiredIndex -lt 1 -or $requiredIndex -ge $separatorIndex) {
            throw "SelfTest failed: 安全フラグがアプリ引数より前にありません: $required"
        }
    }

    $runRejected = $false
    try {
        Get-MaimaiSafeDotNetArguments -Command run -DotNetArguments @("--project", "sample.csproj") | Out-Null
    }
    catch {
        $runRejected = $true
    }

    if (-not $runRejected) {
        throw "SelfTest failed: --no-buildなしのrunが許可されました。"
    }

    $runArguments = @(Get-MaimaiSafeDotNetArguments `
        -Command run `
        -DotNetArguments @("--no-build", "--project", "sample.csproj", "--", "--help"))
    if ($runArguments -contains "-m:1" -or $runArguments -contains "-nr:false") {
        throw "SelfTest failed: --no-buildのrunへMSBuild引数が混入しました。"
    }

    $expectedArtifacts = [IO.Path]::GetFullPath((Join-Path $repoA ".local/tmp/test-current"))
    foreach ($commandName in @("build", "test")) {
        $reuseArguments = @(Get-MaimaiSafeDotNetArguments -Command $commandName -RepoRoot $repoA `
            -ReuseTestOutput -DotNetArguments @("sample.csproj", "--no-restore", "--", "--output", "runner-output"))
        $outputIndex = [Array]::IndexOf($reuseArguments, "--artifacts-path")
        $reuseSeparator = [Array]::IndexOf($reuseArguments, "--")
        if ($outputIndex -lt 1 -or $outputIndex -ge $reuseSeparator -or
            $reuseArguments[$outputIndex + 1] -ne $expectedArtifacts -or
            $reuseArguments[$reuseSeparator + 1] -ne "--output" -or
            $reuseArguments -notcontains "--no-restore") {
            throw "SelfTest failed: 再利用先またはテストランナー引数が変わっています。"
        }
    }

    $otherArguments = @(Get-MaimaiSafeDotNetArguments -Command test -RepoRoot $repoB -ReuseTestOutput)
    if ($otherArguments -contains $expectedArtifacts) {
        throw "SelfTest failed: 別チェックアウトとテスト出力が混在します。"
    }

    foreach ($conflict in @("--artifacts-path=other", "--output", "-o", "-p:BaseOutputPath=other",
        "/p:Configuration=Release;ArtifactsPath=other", "-p:UseArtifactsOutput=false", "@arguments.rsp")) {
        $rejected = $false
        try { Get-MaimaiSafeDotNetArguments -Command test -RepoRoot $repoA -ReuseTestOutput -DotNetArguments @($conflict) | Out-Null }
        catch { $rejected = $true }
        if (-not $rejected) { throw "SelfTest failed: 出力先競合を受け入れました: $conflict" }
    }
    foreach ($unsupported in @("publish", "run")) {
        $rejected = $false
        try { Get-MaimaiSafeDotNetArguments -Command $unsupported -RepoRoot $repoA -ReuseTestOutput -DotNetArguments @("--no-build") | Out-Null }
        catch { $rejected = $true }
        if (-not $rejected) { throw "SelfTest failed: 再利用対象外のコマンドを受け入れました。" }
    }

    $legacyArguments = @(Get-MaimaiSafeDotNetArguments -Command test -DotNetArguments @("sample.csproj", "--artifacts-path", "custom"))
    if (@($legacyArguments | Where-Object { $_ -eq "--artifacts-path" }).Count -ne 1 -or $legacyArguments[-1] -ne "custom") {
        throw "SelfTest failed: 明示指定のない既存呼出しを変更しました。"
    }

    $lease = Enter-MaimaiDotNetBuildMutex -RepoRoot $repoA -TimeoutSeconds 1
    try {
        if ($lease.Name -ne $nameA1) {
            throw "SelfTest failed: 取得したMutex名が一致しません。"
        }
    }
    finally {
        Exit-MaimaiDotNetBuildMutex -Lease $lease
    }

    Write-Host "SelfTest OK"
}

if ($PSCmdlet.ParameterSetName -eq "SelfTest") {
    Invoke-SelfTest
    return
}

$repoRootFullPath = [System.IO.Path]::GetFullPath($RepoRoot)
Invoke-MaimaiSafeDotNet `
    -Command $Command `
    -DotNetArguments $DotNetArguments `
    -ReuseTestOutput:$ReuseTestOutput `
    -RepoRoot $repoRootFullPath `
    -MutexTimeoutSeconds $MutexTimeoutSeconds
