<#
.SYNOPSIS
  Validates a published Jellyfin-Upscaler-Plugin GitHub release end-to-end.

.DESCRIPTION
  Runs AFTER `gh release create`. It downloads every ZIP asset from the named
  release, verifies each is a well-formed plugin bundle (no Moq/Mono.Cecil/
  InstrumentationEngine/CodeCoverage/Scripts leak-through from a `dotnet test`
  output), and confirms the MD5 matches the live manifest checksum.
  (Jellyfin's plugin installer computes MD5 of the downloaded ZIP and rejects
  the package when it doesn't match the 32-char hex `checksum` in the manifest.)

  It also asserts that every USER-VISIBLE version string in the local checkout
  (configurationpage.html header + PluginVersion, the three JS PLUGIN_VERSION
  consts, meta.json, and the csproj Version/AssemblyVersion/FileVersion) equals
  the release tag. Those strings compile into the DLL, so the ZIP/meta check
  cannot see them — this is the guard that would have caught the v1.7.10 drift
  where the dashboard still rendered "v1.7.9" after release.

  Exits 1 on ANY mismatch. Designed so the release is only marked "done" when
  this script passes — this is the guard that would have caught the v1.6.1.11
  wrong-ZIP-upload where a 13.9 MB test-binary got hosted instead of the 1.7 MB
  plugin bundle.

.PARAMETER Tag
  Release tag to verify. E.g. 'v1.6.1.12'.

.PARAMETER Repo
  GitHub repo in owner/name form. Defaults to Kuschel-code/JellyfinUpscalerPlugin.

.PARAMETER ManifestUrl
  Legacy override, no longer used for the checksum source: since v1.8.3.5 the
  script asserts ALL THREE live feeds (manifest.json, repository-jellyfin.json,
  repository-simple.json) agree on the release entry and checksum.

.EXAMPLE
  pwsh ./Scripts/verify-release.ps1 -Tag v1.6.1.12
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Tag,

    [string]$Repo = "Kuschel-code/JellyfinUpscalerPlugin",

    [string]$ManifestUrl = "https://raw.githubusercontent.com/Kuschel-code/JellyfinUpscalerPlugin/main/repository-jellyfin.json"
)

$ErrorActionPreference = "Stop"

# Prereleases have a SHA-256 sidecar and must stay out of every stable feed.
if ($Tag -cmatch '^v[0-9]+(\.[0-9]+){3}-alpha\.[0-9]+$') {
    if ($Repo -ne 'Kuschel-code/JellyfinUpscalerPlugin') { throw 'Unsupported repository for alpha validation' }
    $python = if (Get-Command python3 -ErrorAction SilentlyContinue) { 'python3' } else { 'python' }
    & $python (Join-Path $PSScriptRoot 'project_assistants.py') $Tag
    if ($LASTEXITCODE -ne 0) { throw 'Alpha release verification failed' }
    return
}

. (Join-Path $PSScriptRoot "release-validation.ps1")
$repoRoot = Split-Path -Parent $PSScriptRoot
$localMeta = Get-Content -LiteralPath (Join-Path $repoRoot "meta.json") -Raw | ConvertFrom-Json
$expectedAbi = $localMeta.targetAbi
$expectedFeedAbi = if ($expectedAbi -match '^\d+\.\d+\.\d+$') { "$expectedAbi.0" } else { $expectedAbi }

$fail = $false
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("verify-release-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
# $env:TEMP on Windows returns the 8.3 short path (e.g. C:\Users\KUSCHE~1\...),
# but Get-ChildItem.FullName returns the resolved long-path form. That length
# mismatch silently broke Substring-based relative-path extraction here. Neither
# Resolve-Path nor Convert-Path expand 8.3 — only Get-Item.FullName does.
$tmp = (Get-Item -LiteralPath $tmp).FullName

try {
    # v1.8.3.5 — ALL THREE plugin feeds must carry the release, consistently.
    # Issue #74 root cause: manifest.json (the most-advertised feed) silently
    # lagged behind because only repository-jellyfin/-simple were maintained.
    # Any feed missing the tag entry, pointing its sourceUrl at a different
    # tag, or carrying a diverging checksum fails the release.
    Write-Host "=== Fetching all three live feeds ===" -ForegroundColor Cyan
    $tagVersionFeed = $Tag.TrimStart("v")
    $rawBase = "https://raw.githubusercontent.com/$Repo/main"
    $feedUrls = @(
        "$rawBase/manifest.json",
        "$rawBase/repository-jellyfin.json",
        "$rawBase/repository-simple.json"
    )
    $feedChecksums = @{}
    $feedEntries = @{}
    foreach ($feedUrl in $feedUrls) {
        $feedName = Split-Path -Leaf $feedUrl
        try {
            $feed = Invoke-RestMethod -Uri $feedUrl
        } catch {
            Write-Host ("  [FAIL] " + $feedName + ": fetch failed (" + $_.Exception.Message + ")") -ForegroundColor Red
            $fail = $true
            continue
        }
        try {
            $entry = Assert-ReleaseFeedEntry $feed $Tag $Repo $expectedFeedAbi
        } catch {
            Write-Host ("  [FAIL] " + $feedName + ": " + $_.Exception.Message) -ForegroundColor Red
            $fail = $true
            continue
        }
        # Compare every entry field independent of JSON property ordering.
        $canonical = [ordered]@{}
        foreach ($property in $entry.PSObject.Properties | Sort-Object Name) {
            $canonical[$property.Name] = $property.Value
        }
        $feedEntries[$feedName] = ConvertTo-Json $canonical -Depth 20 -Compress
        $feedChecksums[$feedName] = $entry.checksum.ToLower()
        Write-Host ("  [OK] " + $feedName + " -> checksum " + $entry.checksum.ToLower() + ", targetAbi " + $entry.targetAbi)
    }
    if (@($feedEntries.Values | Select-Object -Unique).Count -gt 1) {
        Write-Host "  [FAIL] feeds disagree on the release entry" -ForegroundColor Red
        $fail = $true
    }
    if ($feedChecksums.Count -eq 0) {
        Write-Host "FAIL: no feed carries tag $Tag - nothing to verify the ZIP against" -ForegroundColor Red
        exit 1
    }
    $manifestChecksum = ($feedChecksums.Values | Select-Object -First 1)

    Write-Host ""
    Write-Host "=== Source version-string consistency (local checkout) ===" -ForegroundColor Cyan
    # Guards the whole class of "displayed version lagged behind the release" drift.
    # v1.7.10 shipped with Configuration/configurationpage.html still rendering "v1.7.9"
    # because a manual bump missed it - and these strings compile INTO the DLL, so the
    # post-publish ZIP/meta check below cannot see them. Every USER-VISIBLE version
    # string in the checkout must equal the release tag, or the release is not "done".
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $tagVersion = $Tag.TrimStart("v")                                # e.g. 1.7.11
    $tagVersion4 = if ($tagVersion -match '^\d+\.\d+\.\d+$') { "$tagVersion.0" } else { $tagVersion }  # csproj uses x.y.z.0

    $versionChecks = @(
        @{ File = "Configuration/configurationpage.html"; Pattern = 'upscaler-header-meta">v([\d.]+)';            Expect = $tagVersion  },
        @{ File = "Configuration/configurationpage.html"; Pattern = "config\.PluginVersion = '([\d.]+)'";          Expect = $tagVersion  },
        @{ File = "Configuration/player-integration.js";  Pattern = "PLUGIN_VERSION = '([\d.]+)'";                 Expect = $tagVersion  },
        @{ File = "Configuration/quick-menu.js";          Pattern = "PLUGIN_VERSION = '([\d.]+)'";                 Expect = $tagVersion  },
        @{ File = "Configuration/sidebar-upscaler.js";    Pattern = "PLUGIN_VERSION = '([\d.]+)'";                 Expect = $tagVersion  },
        @{ File = "meta.json";                            Pattern = '"version"\s*:\s*"([\d.]+)"';                  Expect = $tagVersion  },
        # ALL THREE local feed files must lead with the new release (first "version" in
        # each file = newest entry). Local counterpart of the live triple-feed assert.
        @{ File = "manifest.json";                        Pattern = '"version"\s*:\s*"([\d.]+)"';                  Expect = $tagVersion4 },
        @{ File = "repository-jellyfin.json";             Pattern = '"version"\s*:\s*"([\d.]+)"';                  Expect = $tagVersion4 },
        @{ File = "repository-simple.json";               Pattern = '"version"\s*:\s*"([\d.]+)"';                  Expect = $tagVersion4 },
        # v1.8.3.5 follow-up: README + config default drifted for TWO releases
        # (README body said v1.8.3.3, PluginConfiguration default said 1.7.7)
        # because none of them were guarded. Now they are.
        @{ File = "README.md";                            Pattern = '\*\*Stable source on main\*\* · v([\d.]+)';    Expect = $tagVersion  },
        @{ File = "README.md";                            Pattern = '<a href="https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/latest">v([\d.]+)</a>'; Expect = $tagVersion  },
        @{ File = "README.md";                            Pattern = 'AI Upscaler Plugin v([\d.]+)\s+│';            Expect = $tagVersion  },
        @{ File = "PluginConfiguration.cs";               Pattern = 'PluginVersion \{ get; set; \} = "([\d.]+)"';  Expect = $tagVersion  },
        @{ File = "JellyfinUpscalerPlugin.csproj";        Pattern = '<Version>([\d.]+)</Version>';                 Expect = $tagVersion4 },
        @{ File = "JellyfinUpscalerPlugin.csproj";        Pattern = '<AssemblyVersion>([\d.]+)</AssemblyVersion>'; Expect = $tagVersion4 },
        @{ File = "JellyfinUpscalerPlugin.csproj";        Pattern = '<FileVersion>([\d.]+)</FileVersion>';         Expect = $tagVersion4 }
    )

    foreach ($chk in $versionChecks) {
        $path = Join-Path $repoRoot $chk.File
        if (-not (Test-Path $path)) {
            Write-Host ("  [FAIL] missing file: " + $chk.File) -ForegroundColor Red
            $fail = $true
            continue
        }
        $content = Get-Content -LiteralPath $path -Raw
        $m = [regex]::Match($content, $chk.Pattern)
        if (-not $m.Success) {
            Write-Host ("  [FAIL] " + $chk.File + ": version pattern not found (/" + $chk.Pattern + "/)") -ForegroundColor Red
            $fail = $true
        } elseif ($m.Groups[1].Value -ne $chk.Expect) {
            Write-Host ("  [FAIL] " + $chk.File + ": found '" + $m.Groups[1].Value + "', expected '" + $chk.Expect + "'") -ForegroundColor Red
            $fail = $true
        } else {
            Write-Host ("  [OK] " + $chk.File + " = " + $m.Groups[1].Value)
        }
    }

    Write-Host ""
    Write-Host "=== Dockerfile APP_VERSION defaults (must be NONE) ===" -ForegroundColor Cyan
    # v1.8.3.13 - same drift class as the manifest.json/#74 case: the service
    # reads its runtime version from the APP_VERSION build arg, so a stale
    # default in a Dockerfile makes /status, /health and the dashboard report a
    # wrong version. CI injects it from the release tag; no Dockerfile may
    # carry a default. Tamper-probe: add "ARG APP_VERSION=1.2.3" -> must FAIL.
    $dockerfiles = Get-ChildItem -Path (Join-Path $repoRoot "docker-ai-service") -Filter "Dockerfile*" -File
    if ($dockerfiles.Count -lt 7) {
        Write-Host ("  [FAIL] expected >=7 Dockerfiles, found " + $dockerfiles.Count) -ForegroundColor Red
        $fail = $true
    }
    foreach ($df in $dockerfiles) {
        $bad = Select-String -Path $df.FullName -Pattern '^\s*ARG\s+APP_VERSION\s*=' -AllMatches
        if ($bad) {
            Write-Host ("  [FAIL] " + $df.Name + " carries an APP_VERSION default: " + $bad.Line.Trim()) -ForegroundColor Red
            $fail = $true
        } elseif (-not (Select-String -Path $df.FullName -Pattern '^\s*ARG\s+APP_VERSION\s*$' -Quiet)) {
            Write-Host ("  [FAIL] " + $df.Name + ": no 'ARG APP_VERSION' declaration found") -ForegroundColor Red
            $fail = $true
        } else {
            Write-Host ("  [OK] " + $df.Name + " (no default, arg declared)")
        }
    }

    Write-Host ""
    Write-Host "=== UI field consistency (JS selectors vs HTML ids) ===" -ForegroundColor Cyan
    # Kills the v1.8.3.3 class: config-page JS referencing a removed element id
    # compiles clean (EmbeddedResource) and only crashes at runtime.
    $py = (Get-Command python -ErrorAction SilentlyContinue) ?? (Get-Command python3 -ErrorAction SilentlyContinue)
    if ($py) {
        & $py.Source (Join-Path $PSScriptRoot "check_ui_field_consistency.py")
        if ($LASTEXITCODE -ne 0) {
            Write-Host "  [FAIL] UI field consistency check failed" -ForegroundColor Red
            $fail = $true
        }
    } else {
        Write-Host "  [FAIL] python not found - cannot run check_ui_field_consistency.py" -ForegroundColor Red
        $fail = $true
    }

    Write-Host ""
    Write-Host "=== Downloading release assets for $Tag ===" -ForegroundColor Cyan
    # GitHub can temporarily return assets=[] in the release detail endpoint even
    # while its dedicated assets endpoint lists the uploaded, downloadable ZIP.
    # gh release download uses the former. Resolve the release ID, then inspect
    # and download every ZIP from the dedicated endpoint instead.
    $releaseId = & gh api "repos/$Repo/releases/tags/$Tag" --jq '.id'
    if ($LASTEXITCODE -ne 0 -or -not $releaseId) {
        Write-Host "FAIL: cannot resolve GitHub release $Tag" -ForegroundColor Red
        exit 1
    }
    $assetsJson = & gh api "repos/$Repo/releases/$releaseId/assets"
    if ($LASTEXITCODE -ne 0 -or -not $assetsJson) {
        Write-Host "FAIL: cannot list GitHub release assets for $Tag" -ForegroundColor Red
        exit 1
    }
    $zipAssets = @($assetsJson | ConvertFrom-Json | Where-Object { $_.name -like '*.zip' })
    if ($zipAssets.Count -eq 0) {
        Write-Host "FAIL: no ZIP assets in release" -ForegroundColor Red
        exit 1
    }
    foreach ($asset in $zipAssets) {
        if ($asset.state -ne 'uploaded') {
            Write-Host ("FAIL: release asset " + $asset.name + " is not uploaded") -ForegroundColor Red
            exit 1
        }
        try {
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile (Join-Path $tmp $asset.name)
        } catch {
            Write-Host ("FAIL: cannot download release asset " + $asset.name + ": " + $_.Exception.Message) -ForegroundColor Red
            exit 1
        }
    }
    $zips = Get-ChildItem -Path $tmp -Filter "*.zip"

    foreach ($zip in $zips) {
        Write-Host ""
        Write-Host ("=== Verifying " + $zip.Name + " ===") -ForegroundColor Cyan

        $md5 = (Get-FileHash -Algorithm MD5 -Path $zip.FullName).Hash.ToLower()
        $sha = (Get-FileHash -Algorithm SHA256 -Path $zip.FullName).Hash.ToLower()
        Write-Host ("  size: " + $zip.Length + " bytes")
        Write-Host ("  md5 (manifest): " + $md5)
        Write-Host ("  sha256 (info):  " + $sha)

        if ($md5 -ne $manifestChecksum) {
            Write-Host ("  [FAIL] MD5 does not match manifest checksum (Jellyfin expects MD5)") -ForegroundColor Red
            $fail = $true
        } else {
            Write-Host "  [OK] MD5 matches manifest"
        }

        $assetUrl = "https://github.com/$Repo/releases/download/$Tag/" + $zip.Name
        foreach ($entryJson in $feedEntries.Values) {
            if (($entryJson | ConvertFrom-Json).sourceUrl -cne $assetUrl) {
                Write-Host "  [FAIL] downloaded ZIP name differs from the feed asset" -ForegroundColor Red
                $fail = $true
            }
        }
        try {
            Assert-PluginArchive $zip.FullName $Tag $expectedAbi (Join-Path $tmp ($zip.BaseName + '-unzipped'))
            Write-Host '  [OK] exact runtime payload, assembly identities, versions and metadata'
        } catch {
            Write-Host ("  [FAIL] " + $_.Exception.Message) -ForegroundColor Red
            $fail = $true
        }
    }

    Write-Host ""
    if ($fail) {
        Write-Host ">>> RELEASE VERIFICATION FAILED <<<" -ForegroundColor Red
        exit 1
    } else {
        Write-Host ">>> RELEASE VERIFICATION PASSED <<<" -ForegroundColor Green
        exit 0
    }
} finally {
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
}
