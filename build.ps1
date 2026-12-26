<#
.SYNOPSIS
Builds RomTrace for Windows, macOS and Linux, and packs each one, with the source code.

.DESCRIPTION
For each system it makes one package holding RomTrace, RomTrace.Mcp (for AI agents) and the
two converter tools (LoggerXmlToJson and RomDefsXmlToJson). Each package carries its own copy
of .NET, so nothing has to be installed to run it. Windows gets a .zip; macOS and Linux get a
.tar.gz, which keeps the programs runnable. The release's source code goes alongside as a .zip.

Everything goes in artifacts\<version>, with a SHA256SUMS.txt listing each file's checksum.

Needs the .NET 10 SDK and git. Runs in Windows PowerShell or PowerShell 7, on any of the
three systems.

.PARAMETER Version
The version number, like 1.2.0. Defaults to today's date, like 2026.11.14.

.PARAMETER Systems
Which systems to build for. Defaults to all of them:
win-x86 (Windows; 32-bit, for the cable drivers), osx-x64 (Intel Macs), osx-arm64 (Apple
silicon Macs), linux-x64 and linux-arm64.

.PARAMETER SkipTests
Don't run the tests first.

.PARAMETER AllowUncommitted
Build even with uncommitted changes. The source .zip is made from the last commit, so it
won't match the programs; for trying the script out, not for a release.

.EXAMPLE
.\build.ps1 -Version 1.2.0

.EXAMPLE
.\build.ps1 -Systems win-x86,linux-x64 -SkipTests
#>
param(
    # Only plain versions, like 1.2.0 or 1.2.0-beta1. The version names the folder this
    # script empties first, so something like ".." must never get through, and .NET only
    # accepts versions of this shape.
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')]
    [string]$Version = (Get-Date -Format 'yyyy.M.d'),
    # In lower case only: dotnet and the checks in this script expect the names exactly so.
    [ValidateSet('win-x86', 'osx-x64', 'osx-arm64', 'linux-x64', 'linux-arm64', IgnoreCase = $false)]
    [string[]]$Systems = @('win-x86', 'osx-x64', 'osx-arm64', 'linux-x64', 'linux-arm64'),
    [switch]$SkipTests,
    [switch]$AllowUncommitted
)

# Stop at the first error, rather than carry on and make a broken package.
$ErrorActionPreference = 'Stop'

$repo = $PSScriptRoot
$releaseFolder = Join-Path $repo (Join-Path 'artifacts' $Version)
$stagingFolder = Join-Path $releaseFolder 'staging'

# The programs that go in each package. They're all published into one folder, so they
# share the one copy of .NET in it.
$programs = @(
    (Join-Path $repo 'src/RomTrace.Web/RomTrace.Web.csproj'),
    (Join-Path $repo 'src/RomTrace.Mcp/RomTrace.Mcp.csproj'),
    (Join-Path $repo 'Tools/LoggerXmlToJson/LoggerXmlToJson/LoggerXmlToJson.csproj'),
    (Join-Path $repo 'Tools/RomDefsXmlToJson/RomDefsXmlToJson/RomDefsXmlToJson.csproj')
)

# The solutions whose tests run first: the app's and each tool's own.
$solutions = @(
    (Join-Path $repo 'RomTrace.slnx'),
    (Join-Path $repo 'Tools/LoggerXmlToJson/LoggerXmlToJson.slnx'),
    (Join-Path $repo 'Tools/RomDefsXmlToJson/RomDefsXmlToJson.slnx'),
    (Join-Path $repo 'Tools/PracticeRom/PracticeRom.slnx'),
    (Join-Path $repo 'Tools/PatchDataFinder/PatchDataFinder.slnx')
)

# Runs a command-line program, and stops the script if it fails. PowerShell doesn't stop
# by itself when a program (rather than a PowerShell command) fails.
function Invoke-Program {
    param([string]$Program, [string[]]$Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Program $($Arguments -join ' ') failed (exit code $LASTEXITCODE)."
    }
}

function Write-Step {
    param([string]$Text)
    Write-Host ''
    Write-Host "== $Text" -ForegroundColor Cyan
}

# A release's source code must be what the programs were built from, so there must be
# nothing uncommitted.
function Assert-NothingUncommitted {
    $changes = git -C $repo status --porcelain
    if ($LASTEXITCODE -ne 0) {
        throw 'git status failed. Is git installed, and is this the RomTrace repository?'
    }
    if ($changes) {
        if ($AllowUncommitted) {
            Write-Warning 'There are uncommitted changes. The source .zip is the last commit, so it won''t match the programs.'
        }
        else {
            throw "There are uncommitted changes, so the source .zip wouldn't match the programs. Commit them, or use -AllowUncommitted to try the script out."
        }
    }
}

function Invoke-Tests {
    foreach ($solution in $solutions) {
        Write-Step "Testing $(Split-Path $solution -Leaf)"
        Invoke-Program 'dotnet' @('test', $solution, '-c', 'Release', '--nologo', '-v', 'q')
    }
}

# The source code, exactly as committed, in a folder named after the release.
function New-SourcePackage {
    $name = "RomTrace-$Version-source"
    Write-Step "Packing the source code"
    $zip = Join-Path $releaseFolder "$name.zip"
    Invoke-Program 'git' @('-C', $repo, 'archive', '--format=zip', "--prefix=$name/", '-o', $zip, 'HEAD')
}

# Builds every program for one system into one folder, then packs that folder.
function New-SystemPackage {
    param([string]$System)

    $name = "RomTrace-$Version-$System"
    $folder = Join-Path $stagingFolder $name
    Write-Step "Building for $System"

    foreach ($project in $programs) {
        # --self-contained: the package carries .NET, so it doesn't have to be installed.
        Invoke-Program 'dotnet' @('publish', $project, '-c', 'Release', '-r', $System, '--self-contained',
            "-p:Version=$Version", '-o', $folder, '--nologo', '-v', 'q')
    }

    # Every package gets the README, which says how to run RomTrace and the tools, and the
    # licences: RomTrace's, and those of the code from others that the package carries,
    # which must go with that code.
    foreach ($document in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt')) {
        Copy-Item (Join-Path $repo $document) $folder
    }
    # The guides the README links to.
    New-Item -ItemType Directory -Force (Join-Path $folder 'docs') | Out-Null
    foreach ($guide in @('USER-GUIDE.md', 'LIVE-TUNING.md', 'AI-AGENT.md')) {
        Copy-Item (Join-Path $repo (Join-Path 'docs' $guide)) (Join-Path $folder 'docs')
    }
    Copy-Item -Recurse (Join-Path $repo 'docs/images') (Join-Path $folder 'docs')
    # Version 3 of the GPL. A package as a whole is under it, because of Serilog's licence,
    # and whoever gets the package must get a copy.
    Copy-Item (Join-Path $repo 'packaging/LICENSE-GPL-3.0.txt') $folder
    # .NET's own list of code from others. A package carries its own copy of .NET, so it
    # must carry these too. They're for the .NET version named in THIRD-PARTY-NOTICES.txt.
    foreach ($document in @('THIRD-PARTY-NOTICES-dotnet.txt', 'THIRD-PARTY-NOTICES-aspnetcore.txt')) {
        Copy-Item (Join-Path $repo (Join-Path 'packaging' $document)) $folder
    }

    # Packed by a small C# program, which writes the .zip and .tar.gz the same way on any
    # computer, and marks the programs runnable for macOS and Linux.
    $packer = Join-Path $repo 'packaging/Pack.cs'
    if ($System.StartsWith('win')) {
        Write-Step "Packing $name.zip"
        Invoke-Program 'dotnet' @('run', $packer, '--', $folder, (Join-Path $releaseFolder "$name.zip"))
    }
    else {
        Write-Step "Packing $name.tar.gz"
        # The programs to mark runnable. createdump is .NET's own, for writing a crash dump.
        $runnable = @('RomTrace', 'RomTrace.Mcp', 'LoggerXmlToJson', 'RomDefsXmlToJson')
        if (Test-Path (Join-Path $folder 'createdump')) {
            $runnable += 'createdump'
        }
        Invoke-Program 'dotnet' (@('run', $packer, '--', $folder, (Join-Path $releaseFolder "$name.tar.gz")) + $runnable)
    }
}

# A list of each file's SHA-256, so a download can be checked. The same layout as the
# sha256sum program's, so "sha256sum -c SHA256SUMS.txt" checks them on Linux.
function New-Checksums {
    $files = Get-ChildItem $releaseFolder -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name
    $lines = foreach ($file in $files) {
        $hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($file.Name)"
    }
    $sums = Join-Path $releaseFolder 'SHA256SUMS.txt'
    # Plain UTF-8 with Unix line ends, so sha256sum reads it.
    [System.IO.File]::WriteAllText($sums, (($lines -join "`n") + "`n"))
}

Assert-NothingUncommitted
if (-not $SkipTests) {
    Invoke-Tests
}

# Start each release from an empty folder, so nothing from an earlier build is left in it.
if (Test-Path $releaseFolder) {
    Remove-Item $releaseFolder -Recurse -Force
}
New-Item -ItemType Directory $releaseFolder | Out-Null

$finished = $false
try {
    New-SourcePackage
    # Each system once, even if it was named twice.
    foreach ($system in ($Systems | Select-Object -Unique)) {
        New-SystemPackage $system
    }
    Remove-Item $stagingFolder -Recurse -Force
    New-Checksums
    $finished = $true
}
finally {
    # Half a release could be mistaken for a whole one, so leave none: whether a step
    # failed or the script was stopped with Ctrl+C. (Only "finally" runs for Ctrl+C.)
    if (-not $finished) {
        Remove-Item $releaseFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Step "Done: $releaseFolder"
Get-ChildItem $releaseFolder -File | ForEach-Object {
    Write-Host ("  {0,-45} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB))
}
