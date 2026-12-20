<#
.SYNOPSIS
    Publishes TiaMcpXE.UI, creates a silent Velopack Setup.exe and optionally publishes the release on GitHub.

.DESCRIPTION
    1) dotnet publish TiaMcpXE.UI to a staging folder, and TiaMcpXE.OfflineReader (self-contained, with OpenPEData)
       into its subfolder OfflineReader, where TiaProjectFile starts it.
    2) vpk pack -> embedded Velopack payload.
    3) TiaMcpXE.SetupLauncher wraps the payload and always runs Setup with --silent
       (reinstall over existing install without repair/already-installed dialogs).
    4) Optional (-PublishGitHub): vpk upload github creates the GitHub release v<Version> with the Velopack feed
       (releases.win.json, full .nupkg) and the script adds TiaMcpXE-Setup-V*.exe to it. The update dialog of
       TiaMcpXE installs any such release, newer or older. The release notes come from release-notes\<Version>.md;
       without that file they are generated from the commit subjects since the previous tag.

.PARAMETER Configuration
    Debug or Release (default: Release).

.PARAMETER Version
    Velopack pack version (default: <Version> of TiaMcpXE.UI.csproj).

.PARAMETER SignParams
    Optional signtool.exe arguments without the file name, e.g.
    '/sha1 <certificate thumbprint> /fd sha256 /tr <timestamp URL> /td sha256'.
    Velopack signs the application binaries and its setup with them, and the script signs the final
    TiaMcpXE-Setup-V*.exe. Default: environment variable TIAMCP_SIGN_PARAMS; without both the setup stays unsigned
    (Windows SmartScreen then shows "unknown publisher").

.PARAMETER SignToolPath
    Optional path to signtool.exe for the final setup; default signtool on PATH or the newest Windows SDK copy.

.PARAMETER PublishGitHub
    Uploads the release to the GitHub repository from <RepositoryUrl> in TiaMcpXE.UI.csproj (tag v<Version>).

.PARAMETER GitHubToken
    Token with write access to the repository's releases (contents: write). Default: environment variable GITHUB_TOKEN.

.PARAMETER ReleaseNotesPath
    Markdown file with the release notes (default: release-notes\<Version>.md). Used by vpk pack (shown in the update
    dialog) and as the body of the GitHub release. Without the file the notes are the commit subjects since the
    previous v* tag.

.PARAMETER Prerelease
    Marks the GitHub release as pre-release (TiaMcpXE lists it only with "Pre-releases" ticked).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Pack-TiaMcpUI.ps1

.EXAMPLE
    $env:GITHUB_TOKEN = '<token>'; .\scripts\Pack-TiaMcpUI.ps1 -Version 0.2.0 -PublishGitHub
#>

# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$Version = '',
    [string]$SignParams = $env:TIAMCP_SIGN_PARAMS,
    [string]$SignToolPath = '',
    [switch]$PublishGitHub,
    [string]$GitHubToken = $env:GITHUB_TOKEN,
    [switch]$Prerelease,
    [string]$ReleaseNotesPath = ''
)

$ErrorActionPreference = 'Stop'

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = (Resolve-Path (Join-Path $ScriptDir '..')).Path
$UiProject = Join-Path $RepoRoot 'TiaMcpXE.UI\TiaMcpXE.UI.csproj'
$ReaderProject = Join-Path $RepoRoot 'TiaMcpXE.OfflineReader\TiaMcpXE.OfflineReader.csproj'
$LauncherProject = Join-Path $RepoRoot 'TiaMcpXE.SetupLauncher\TiaMcpXE.SetupLauncher.csproj'
$PublishDir = Join-Path $RepoRoot "artifacts\publish\$Configuration"
$VpkStagingDir = Join-Path $RepoRoot 'artifacts\_vpk-staging'
$ReleasesDir = Join-Path $RepoRoot 'artifacts\Releases'
$PayloadPath = Join-Path $RepoRoot 'TiaMcpXE.SetupLauncher\Embedded\SetupPayload.exe'
$IconPath = Join-Path $RepoRoot 'TiaMcpXE.UI\Assets\app.ico'
$VpkVersion = '1.2.161'

function Ensure-VpkTool {
    param([string]$ExpectedVersion)
    $installed = dotnet tool list -g 2>$null | Select-String -Pattern '^\s*vpk\s+' -CaseSensitive:$false
    if ($installed -match "vpk\s+$([regex]::Escape($ExpectedVersion))") {
        return
    }
    Write-Output "==> Installing vpk global tool $ExpectedVersion ..."
    dotnet tool install -g vpk --version $ExpectedVersion
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to install vpk $ExpectedVersion"
    }
}

function Find-SignTool {
    param([string]$ExplicitPath)
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (-not (Test-Path -LiteralPath $ExplicitPath)) {
            throw "signtool.exe not found: $ExplicitPath"
        }
        return $ExplicitPath
    }
    $onPath = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($onPath) {
        return $onPath.Source
    }
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $found = Get-ChildItem -Path $kits -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object { $_.VersionInfo.FileVersionRaw } -Descending |
        Select-Object -First 1
    if (-not $found) {
        throw 'signtool.exe not found; install the Windows SDK or pass -SignToolPath.'
    }
    return $found.FullName
}

# Copies LICENSE.TXT and THIRD-PARTY-NOTICES.TXT of the .NET runtime pack named in the reader's deps.json into
# <ReaderDir>\dotnet-runtime. The pack is looked up in the NuGet global packages folder and in the packs folder of the
# .NET SDK.
function Copy-DotNetRuntimeNotices {
    param([string]$ReaderDir)

    $depsPath = Join-Path $ReaderDir 'TiaMcpXE.OfflineReader.deps.json'
    if (-not (Test-Path -LiteralPath $depsPath)) {
        throw "OfflineReader publish did not produce: $depsPath"
    }
    $deps = [IO.File]::ReadAllText($depsPath) | ConvertFrom-Json
    $packKey = @($deps.libraries.PSObject.Properties.Name |
        Where-Object { $_ -like 'runtimepack.Microsoft.NETCore.App.Runtime.*/*' }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($packKey)) {
        throw "No .NET runtime pack in $depsPath (is the reader still self-contained?)"
    }
    $packId, $packVersion = ($packKey -replace '^runtimepack\.', '') -split '/', 2

    $roots = @()
    if (-not [string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) {
        $roots += Join-Path $env:NUGET_PACKAGES "$($packId.ToLowerInvariant())\$packVersion"
    }
    # A native command writing to stderr would stop Windows PowerShell 5.1 with 'Stop'.
    $ErrorActionPreference = 'Continue'
    $localsLine = @(dotnet nuget locals global-packages --list 2>$null) | Select-Object -First 1
    if ($localsLine -match 'global-packages:\s*(.+)$') {
        $roots += Join-Path $Matches[1].Trim() "$($packId.ToLowerInvariant())\$packVersion"
    }
    $roots += Join-Path $env:USERPROFILE ".nuget\packages\$($packId.ToLowerInvariant())\$packVersion"
    $dotnetExe = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnetExe) {
        $roots += Join-Path (Split-Path -Parent $dotnetExe.Source) "packs\$packId\$packVersion"
    }

    $packDir = $roots | Where-Object {
        (Test-Path -LiteralPath (Join-Path $_ 'LICENSE.TXT')) -and (Test-Path -LiteralPath (Join-Path $_ 'THIRD-PARTY-NOTICES.TXT'))
    } | Select-Object -First 1
    if (-not $packDir) {
        throw "LICENSE.TXT and THIRD-PARTY-NOTICES.TXT of $packId $packVersion not found in: $($roots -join '; ')"
    }

    $targetDir = Join-Path $ReaderDir 'dotnet-runtime'
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    foreach ($name in @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT')) {
        Copy-Item -LiteralPath (Join-Path $packDir $name) -Destination (Join-Path $targetDir $name) -Force
    }
    Write-Output "    .NET runtime notices: $packId $packVersion -> $targetDir"
}

function Assert-VelopackNoticesVersion {
    param([string]$ProjectPath, [string]$ToolVersion, [string]$NoticesPath)

    [xml]$proj = Get-Content -LiteralPath $ProjectPath -ErrorAction Stop
    $packageVersion = @($proj.Project.ItemGroup.PackageReference | Where-Object { $_.Include -eq 'Velopack' } |
        ForEach-Object { $_.Version }) | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($packageVersion)) {
        throw "No PackageReference Velopack in $ProjectPath"
    }
    if ($packageVersion -ne $ToolVersion) {
        throw "TiaMcpXE.UI.csproj uses Velopack $packageVersion, but this script installs vpk $ToolVersion. Use the same version in both."
    }
    if (-not (Test-Path -LiteralPath $NoticesPath)) {
        throw "Not found: $NoticesPath"
    }
    $firstLine = Get-Content -LiteralPath $NoticesPath -TotalCount 1
    if ($firstLine -notmatch '^Velopack (\S+):' -or $Matches[1] -ne $packageVersion) {
        throw ("THIRD-PARTY-NOTICES-Velopack.txt is not for Velopack $packageVersion (first line: '$firstLine'). " +
            "Regenerate it: GitHub Actions > Velopack notices > Run workflow, or scripts/velopack-notices/generate.sh.")
    }
}

function Get-UiProjectVersion {
    param([string]$ProjectPath)
    [xml]$proj = Get-Content -LiteralPath $ProjectPath -ErrorAction Stop
    $version = $proj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($version)) {
        throw "No <Version> found in $ProjectPath"
    }
    return $version.Trim()
}

function Get-UiProjectProperty {
    param([string]$ProjectPath, [string]$Name)
    [xml]$proj = Get-Content -LiteralPath $ProjectPath -ErrorAction Stop
    $value = $proj.Project.PropertyGroup | ForEach-Object { $_.$Name } | Where-Object { $_ } | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "No <$Name> found in $ProjectPath"
    }
    return $value.Trim()
}

function Publish-GitHubRelease {
    param([string]$RepoUrl, [string]$Token, [string]$Tag, [string]$ReleaseName, [string]$FeedDir, [string]$SetupFile, [bool]$Pre,
        [string]$NotesFile)

    Write-Output "==> Publishing GitHub release $Tag -> $RepoUrl"
    $uploadArgs = @(
        'upload', 'github',
        '-o', $FeedDir,
        '--repoUrl', $RepoUrl,
        '--token', $Token,
        '--publish',
        '--merge',
        '--tag', $Tag,
        '--releaseName', $ReleaseName
    )
    if ($Pre) {
        $uploadArgs += '--pre'
    }
    & vpk @uploadArgs
    if ($LASTEXITCODE -ne 0) {
        throw "vpk upload github failed with exit code $LASTEXITCODE"
    }

    # The silent setup launcher is not part of the Velopack feed: attach it to the release as the download for new users.
    if ($RepoUrl -notmatch '^https://github\.com/([^/]+)/([^/]+?)(\.git)?/?$') {
        throw "RepositoryUrl is not a GitHub repository URL: $RepoUrl"
    }
    $apiRepo = "https://api.github.com/repos/$($Matches[1])/$($Matches[2])"
    $headers = @{
        Authorization = "Bearer $Token"
        Accept = 'application/vnd.github+json'
        'User-Agent' = 'TiaMcpXE-Pack'
    }
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $release = Invoke-RestMethod -Method Get -Uri "$apiRepo/releases/tags/$Tag" -Headers $headers
    $setupName = Split-Path -Leaf $SetupFile
    foreach ($existing in @($release.assets | Where-Object { $_.name -eq $setupName })) {
        Invoke-RestMethod -Method Delete -Uri "$apiRepo/releases/assets/$($existing.id)" -Headers $headers | Out-Null
    }
    $uploadUrl = ($release.upload_url -replace '\{.*\}$', '') + '?name=' + [Uri]::EscapeDataString($setupName)
    Invoke-RestMethod -Method Post -Uri $uploadUrl -Headers $headers -ContentType 'application/octet-stream' -InFile $SetupFile | Out-Null

    # vpk upload github does not set the release body on a merge: write the release notes explicitly.
    $notes = [IO.File]::ReadAllText($NotesFile, [Text.Encoding]::UTF8)
    $patch = @{ body = $notes } | ConvertTo-Json -Compress
    Invoke-RestMethod -Method Patch -Uri "$apiRepo/releases/$($release.id)" -Headers $headers -ContentType 'application/json; charset=utf-8' `
        -Body ([Text.Encoding]::UTF8.GetBytes($patch)) | Out-Null
    Write-Output "    Release notes: $NotesFile"
    Write-Output "    Release: $($release.html_url)"
}

# Release notes: release-notes\<Version>.md, otherwise the commit subjects since the previous v* tag (written to the
# staging folder). Returns the path of the notes file.
function Resolve-ReleaseNotes {
    param([string]$ExplicitPath, [string]$Root, [string]$Ver, [string]$OutDir)

    $path = if ([string]::IsNullOrWhiteSpace($ExplicitPath)) { Join-Path $Root "release-notes\$Ver.md" } else { $ExplicitPath }
    if (Test-Path -LiteralPath $path) {
        return (Resolve-Path -LiteralPath $path).Path
    }
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        throw "Release notes not found: $ExplicitPath"
    }

    # git writes to stderr when there is no previous tag; Windows PowerShell 5.1 would stop on that with 'Stop'.
    $ErrorActionPreference = 'Continue'

    $previous = git -C $Root describe --tags --abbrev=0 --match 'v*' "v$Ver^" 2>$null
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($previous)) {
        $previous = git -C $Root describe --tags --abbrev=0 --match 'v*' HEAD 2>$null
        if ($previous -eq "v$Ver") { $previous = $null }
    }
    $range = if ([string]::IsNullOrWhiteSpace($previous)) { 'HEAD' } else { "$($previous.Trim())..HEAD" }
    $subjects = @(git -C $Root log --no-merges --format='- %s' $range 2>$null)
    if ($subjects.Count -eq 0) {
        $subjects = @('- Maintenance release.')
    }
    $lines = @("## TiaMcpXE V$Ver", '') + $subjects
    if (-not [string]::IsNullOrWhiteSpace($previous)) {
        $lines += @('', "Changes since $($previous.Trim()).")
    }
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    $generated = Join-Path $OutDir "release-notes-$Ver.md"
    [IO.File]::WriteAllText($generated, ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding($false)))
    Write-Output "==> No release-notes\$Ver.md: release notes generated from the commits ($range)" | Out-Host
    return $generated
}

if (-not (Test-Path -LiteralPath $UiProject)) {
    throw "UI project not found: $UiProject"
}
if (-not (Test-Path -LiteralPath $LauncherProject)) {
    throw "Setup launcher project not found: $LauncherProject"
}
if (-not (Test-Path -LiteralPath $IconPath)) {
    throw "Icon not found: $IconPath"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-UiProjectVersion -ProjectPath $UiProject
}

$VersionLabel = 'V' + ($Version -replace '\.', '-')
if ($PublishGitHub) {
    if ([string]::IsNullOrWhiteSpace($GitHubToken)) {
        throw 'PublishGitHub needs a token: pass -GitHubToken or set GITHUB_TOKEN.'
    }
    $RepositoryUrl = Get-UiProjectProperty -ProjectPath $UiProject -Name 'RepositoryUrl'
}
$Sign = -not [string]::IsNullOrWhiteSpace($SignParams)
if ($Sign) {
    $SignTool = Find-SignTool -ExplicitPath $SignToolPath
    Write-Output "==> Code signing on (signtool: $SignTool)"
}
else {
    Write-Warning 'Code signing off: pass -SignParams or set TIAMCP_SIGN_PARAMS to sign the setup.'
}

# THIRD-PARTY-NOTICES-Velopack.txt lists the crates of one Velopack version (first line "Velopack <version>: ...").
# The Velopack package, vpk and the notices must name the same version; after raising it, regenerate the notices with
# the GitHub workflow "Velopack notices" (or scripts/velopack-notices/generate.sh).
Assert-VelopackNoticesVersion -ProjectPath $UiProject -ToolVersion $VpkVersion -NoticesPath (Join-Path $RepoRoot 'THIRD-PARTY-NOTICES-Velopack.txt')

Ensure-VpkTool -ExpectedVersion $VpkVersion

Write-Output "==> Publishing TiaMcpXE.UI ($Configuration) -> $PublishDir"
if (Test-Path -LiteralPath $PublishDir) {
    Remove-Item -LiteralPath $PublishDir -Recurse -Force
}
dotnet publish $UiProject -c $Configuration -o $PublishDir --nologo -p:PackSetup=false
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$mainExe = Join-Path $PublishDir 'TiaMcpXE.UI.exe'
if (-not (Test-Path -LiteralPath $mainExe)) {
    throw "Publish did not produce: $mainExe"
}

# TiaProjectFile runs TiaMcpXE.OfflineReader.exe from the folder OfflineReader next to the UI. The CopyOfflineReader
# target of the UI project only fills the build output (bin), not the publish folder, so the reader is published here.
$ReaderPublishDir = Join-Path $PublishDir 'OfflineReader'
Write-Output "==> Publishing TiaMcpXE.OfflineReader ($Configuration) -> $ReaderPublishDir"
if (Test-Path -LiteralPath $ReaderPublishDir) {
    Remove-Item -LiteralPath $ReaderPublishDir -Recurse -Force
}
dotnet publish $ReaderProject -c $Configuration -o $ReaderPublishDir --nologo
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

# dictionaries: data files of OpenPEData for the blocks of a CPU (TiaPlcOnline), with their license texts.
foreach ($required in @('TiaMcpXE.OfflineReader.exe', 'OpenPEData.dll', 'dictionaries\COPYING.LESSER', 'dictionaries\README.txt')) {
    $requiredPath = Join-Path $ReaderPublishDir $required
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "OfflineReader publish did not produce: $requiredPath"
    }
}

# License texts of the .NET runtime that the reader brings along (self-contained): LICENSE.TXT (MIT) and
# THIRD-PARTY-NOTICES.TXT (notices of the components included in the runtime) from the runtime pack that the publish
# used, into OfflineReader\dotnet-runtime. THIRD-PARTY-NOTICES.txt of TiaMcpXE points there.
Copy-DotNetRuntimeNotices -ReaderDir $ReaderPublishDir

# Third-party notices that the setup must contain next to TiaMcpXE.UI.exe.
foreach ($required in @('LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'THIRD-PARTY-NOTICES-Velopack.txt')) {
    $requiredPath = Join-Path $PublishDir $required
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "UI publish did not produce: $requiredPath"
    }
}

Write-Output "==> Creating Velopack payload $Version -> $VpkStagingDir"
if (Test-Path -LiteralPath $VpkStagingDir) {
    Remove-Item -LiteralPath $VpkStagingDir -Recurse -Force
}
New-Item -ItemType Directory -Path $VpkStagingDir -Force | Out-Null
$NotesFile = Resolve-ReleaseNotes -ExplicitPath $ReleaseNotesPath -Root $RepoRoot -Ver $Version -OutDir (Join-Path $RepoRoot 'artifacts')

$vpkArgs = @(
    'pack',
    '-u', 'TiaMcpXE',
    '-v', $Version,
    '-p', $PublishDir,
    '-e', 'TiaMcpXE.UI.exe',
    '--packTitle', 'TiaMcpXE',
    '--icon', $IconPath,
    '--delta', 'none',
    '--noPortable',
    '--releaseNotes', $NotesFile,
    '-o', $VpkStagingDir
)
if ($Sign) {
    $vpkArgs += @('--signParams', $SignParams)
}
& vpk @vpkArgs

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$vpkSetupExe = Join-Path $VpkStagingDir 'TiaMcpXE-win-Setup.exe'
if (-not (Test-Path -LiteralPath $vpkSetupExe)) {
    $found = Get-ChildItem -LiteralPath $VpkStagingDir -Filter '*-Setup.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) {
        $vpkSetupExe = $found.FullName
    }
}
if (-not (Test-Path -LiteralPath $vpkSetupExe)) {
    throw "Velopack did not produce a *-Setup.exe in $VpkStagingDir"
}

$payloadDir = Split-Path -Parent $PayloadPath
if (-not (Test-Path -LiteralPath $payloadDir)) {
    New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null
}
Copy-Item -LiteralPath $vpkSetupExe -Destination $PayloadPath -Force

Write-Output "==> Building silent setup launcher -> $ReleasesDir"
if (Test-Path -LiteralPath $ReleasesDir) {
    Remove-Item -LiteralPath $ReleasesDir -Recurse -Force
}
New-Item -ItemType Directory -Path $ReleasesDir -Force | Out-Null

dotnet publish $LauncherProject -c $Configuration -o $ReleasesDir --nologo
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$builtSetup = Join-Path $ReleasesDir 'TiaMcpXE-Setup.exe'
if (-not (Test-Path -LiteralPath $builtSetup)) {
    throw "Setup launcher did not produce: $builtSetup"
}

$setupExe = Join-Path $ReleasesDir "TiaMcpXE-Setup-$VersionLabel.exe"
if (Test-Path -LiteralPath $setupExe) {
    Remove-Item -LiteralPath $setupExe -Force
}
Rename-Item -LiteralPath $builtSetup -NewName (Split-Path -Leaf $setupExe)

if ($Sign) {
    Write-Output "==> Signing $setupExe"
    $signArgs = @('sign') + @($SignParams -split '\s+' | Where-Object { $_ }) + @($setupExe)
    & $SignTool @signArgs
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed with exit code $LASTEXITCODE"
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $setupExe
    if ($signature.Status -ne 'Valid') {
        throw "Setup signature is $($signature.Status): $($signature.StatusMessage)"
    }
}

if ($PublishGitHub) {
    Publish-GitHubRelease -RepoUrl $RepositoryUrl -Token $GitHubToken -Tag "v$Version" -ReleaseName "TiaMcpXE V$Version" `
        -FeedDir $VpkStagingDir -SetupFile $setupExe -Pre:$Prerelease.IsPresent -NotesFile $NotesFile
}

Write-Output ""
Write-Output "==> Done."
Write-Output "    Setup:  $setupExe"
Write-Output "    Version: $VersionLabel"
Write-Output ("    Signed:  " + $(if ($Sign) { 'yes' } else { 'no' }))
Write-Output "    Behavior: silent reinstall (no already-installed dialog)"
Write-Output ("    GitHub:  " + $(if ($PublishGitHub) { "released as v$Version" } else { 'not published (use -PublishGitHub)' }))
Write-Output "    Install: per-user under %LocalAppData%\TiaMcpXE\"
Write-Output "    Uninstall: Windows Apps & features, or Update.exe uninstall"
exit 0
