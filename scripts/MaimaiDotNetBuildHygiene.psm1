Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Get-MaimaiDotNetBuildMutexName {
    param(
        [Parameter(Mandatory)]
        [string]$RepoRoot
    )

    $normalizedRoot = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd([char[]]@(92, 47)).ToUpperInvariant()
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($normalizedRoot)
    $hash = [System.Security.Cryptography.SHA256]::HashData($bytes)
    $suffix = [System.Convert]::ToHexString($hash).Substring(0, 20)
    return "Global\Maimai.DotNetBuild.$suffix"
}

function Enter-MaimaiDotNetBuildMutex {
    param(
        [Parameter(Mandatory)]
        [string]$RepoRoot,

        [ValidateRange(1, 3600)]
        [int]$TimeoutSeconds = 300
    )

    $mutexName = Get-MaimaiDotNetBuildMutexName -RepoRoot $RepoRoot
    $mutex = [System.Threading.Mutex]::new($false, $mutexName)
    $acquired = $false

    try {
        try {
            $acquired = $mutex.WaitOne([TimeSpan]::FromSeconds($TimeoutSeconds))
        }
        catch [System.Threading.AbandonedMutexException] {
            # 前回の異常終了で放棄されたMutexは、この呼び出しが所有権を引き継いで続行できる。
            $acquired = $true
        }

        if (-not $acquired) {
            throw "別のMaimai build/testが実行中です。Mutex待機が $TimeoutSeconds 秒でタイムアウトしました: $mutexName"
        }

        return [pscustomobject]@{
            Name = $mutexName
            Mutex = $mutex
        }
    }
    catch {
        if (-not $acquired) {
            $mutex.Dispose()
        }

        throw
    }
}

function Exit-MaimaiDotNetBuildMutex {
    param(
        [Parameter(Mandatory)]
        [object]$Lease
    )

    try {
        $Lease.Mutex.ReleaseMutex()
    }
    finally {
        $Lease.Mutex.Dispose()
    }
}

function Get-MaimaiSafeDotNetArguments {
    param(
        [Parameter(Mandatory)]
        [ValidateSet("build", "test", "publish", "run")]
        [string]$Command,

        [string[]]$DotNetArguments = @(),

        [switch]$ReuseTestOutput,

        [string]$RepoRoot
    )

    # 通常テストは用途別の大容量コピーを増やさず、SDKのプロジェクト別出力を再利用する。
    # 既存のpublish・DLL直実行・専用出力を暗黙に移動しないため、呼出し側で明示する。
    $separatorIndex = [Array]::IndexOf([string[]]$DotNetArguments, "--")
    if ($ReuseTestOutput) {
        if ($Command -notin @("build", "test") -or [string]::IsNullOrWhiteSpace($RepoRoot)) {
            throw "ReuseTestOutputはRepoRootを指定したbuild/test専用です。"
        }

        $argumentCount = if ($separatorIndex -lt 0) { $DotNetArguments.Count } else { $separatorIndex }
        for ($index = 0; $index -lt $argumentCount; $index++) {
            $argument = $DotNetArguments[$index]
            if ($argument -match '^(--artifacts-path|--output|-o)(=|$)' -or
                $argument.StartsWith("@")) {
                throw "ReuseTestOutputと出力先指定・応答ファイルは併用できません: $argument"
            }
            if ($argument -match '^(?:--?|/)(?:p|property):(.+)$') {
                foreach ($property in ($Matches[1] -split ';')) {
                    if ($property -match '^(ArtifactsPath|UseArtifactsOutput|ArtifactsPivots|BaseOutputPath|OutputPath|OutDir|BaseIntermediateOutputPath|IntermediateOutputPath|MSBuildProjectExtensionsPath)\s*=') {
                        throw "ReuseTestOutputと出力先プロパティは併用できません: $property"
                    }
                }
            }
        }
    }

    if ($Command -eq "run" -and $DotNetArguments -notcontains "--no-build") {
        throw "dotnet runは長時間Mutexを保持しないよう --no-build が必須です。先に安全入口でbuildしてください。"
    }

    if ($Command -eq "run") {
        # --no-buildのrunにはMSBuild引数を渡さず、実行CLIとの互換性を保つ。
        return @($Command) + @($DotNetArguments)
    }

    $safeBuildArguments = @(
        "--disable-build-servers",
        "-m:1",
        "-nr:false",
        "-p:UseSharedCompilation=false",
        "-p:BuildInParallel=false"
    )

    if ($ReuseTestOutput) {
        $artifactsPath = [System.IO.Path]::GetFullPath((Join-Path $RepoRoot ".local/tmp/test-current"))
        $safeBuildArguments += @("--artifacts-path", $artifactsPath)
        # テスト成果物は配布しないため、Windowsでは修正版Nodeをチェックアウト単位で共有する。
        if ($IsWindows) { $safeBuildArguments += "-p:MaimaiUseSharedPlaywrightNode=true" }
    }

    # 安全フラグはアプリ引数を示す「--」より前へ置き、run先へ誤転送しない。
    if ($separatorIndex -lt 0) {
        return @($Command) + $safeBuildArguments + @($DotNetArguments)
    }

    $beforeSeparator = if ($separatorIndex -gt 0) {
        @($DotNetArguments[0..($separatorIndex - 1)])
    }
    else {
        @()
    }
    $fromSeparator = @($DotNetArguments[$separatorIndex..($DotNetArguments.Count - 1)])
    return @($Command) + $safeBuildArguments + $beforeSeparator + $fromSeparator
}

function Invoke-MaimaiSafeDotNet {
    param(
        [Parameter(Mandatory)]
        [ValidateSet("build", "test", "publish", "run")]
        [string]$Command,

        [string[]]$DotNetArguments = @(),

        [Parameter(Mandatory)]
        [string]$RepoRoot,

        [ValidateRange(1, 3600)]
        [int]$MutexTimeoutSeconds = 300,

        [switch]$MutexAlreadyHeld,

        [switch]$ReuseTestOutput
    )

    $effectiveArguments = Get-MaimaiSafeDotNetArguments -Command $Command -DotNetArguments $DotNetArguments `
        -ReuseTestOutput:$ReuseTestOutput -RepoRoot $RepoRoot
    $lease = $null

    # runは--no-build限定なので排他対象外。build/test/publishだけを確実に直列化する。
    if ($Command -ne "run" -and -not $MutexAlreadyHeld) {
        $lease = Enter-MaimaiDotNetBuildMutex -RepoRoot $RepoRoot -TimeoutSeconds $MutexTimeoutSeconds
    }

    $previousNodeReuse = $env:MSBUILDDISABLENODEREUSE
    try {
        $env:MSBUILDDISABLENODEREUSE = "1"
        & dotnet @effectiveArguments
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            throw "dotnet $Command failed. ExitCode=$exitCode"
        }
    }
    finally {
        $env:MSBUILDDISABLENODEREUSE = $previousNodeReuse
        if ($null -ne $lease) {
            Exit-MaimaiDotNetBuildMutex -Lease $lease
        }
    }
}

Export-ModuleMember -Function @(
    "Get-MaimaiDotNetBuildMutexName",
    "Enter-MaimaiDotNetBuildMutex",
    "Exit-MaimaiDotNetBuildMutex",
    "Get-MaimaiSafeDotNetArguments",
    "Invoke-MaimaiSafeDotNet"
)
