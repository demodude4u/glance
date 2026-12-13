# Builds Glance into .\dist\Glance  (Glance.exe + step\glance-step.exe and its OpenCascade DLLs)
# and the single-file installer .\dist\Glance Setup.exe
#   -Local  also publishes that installer as a local pre-release, which an installed Glance on this PC offers through
#           its own update button (labelled "Local pre-release") and Glance.exe --update --local (see README, Updates)
#   -StepFrom <folder>  takes the STEP reader from there (an installed Glance's step folder) instead of building it,
#           which needs no OpenCascade SDK. Only right while src\StepNative is as it was in that version.
param([switch]$Local, [string]$StepFrom)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist\Glance'

# The native AOT link step locates MSVC through vswhere.exe, which isn't on PATH by default.
$vsInstaller = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
if ((Test-Path "$vsInstaller\vswhere.exe") -and ($env:PATH -notlike "*$vsInstaller*")) { $env:PATH = "$vsInstaller;$env:PATH" }

dotnet publish "$root\src\Glance\Glance.csproj" -c Release -o "$root\build\glance" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Glance build failed' }
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item "$root\build\glance\Glance.exe" $dist

# Explorer thumbnails: the handler DLL that Windows loads and the helper that draws each picture (see README).
dotnet publish "$root\src\ThumbShell\ThumbShell.csproj" -c Release -o "$root\build\thumbshell" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Thumbnail handler build failed' }
dotnet publish "$root\src\Thumb\Thumb.csproj" -c Release -o "$root\build\thumb" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Thumbnail helper build failed' }
Copy-Item "$root\build\thumbshell\GlanceThumbs.dll" $dist
Copy-Item "$root\build\thumb\glance-thumb.exe" $dist

# The command line and MCP server for assistants and scripts (see README, "Command line and MCP").
dotnet publish "$root\src\Cli\Cli.csproj" -c Release -o "$root\build\cli" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Command line build failed' }
Copy-Item "$root\build\cli\glance-cli.exe" $dist
# ...and the Claude Code plugin (the glance skill and the MCP server) as a local marketplace beside it, so that it can be
# added with no network. Its version is Glance's: every release is a new plugin version, which Claude Code needs to
# pick up a change (see README, "Command line and MCP").
$version = ([xml](Get-Content "$root\src\Directory.Build.props")).Project.PropertyGroup.Version
$market = "$dist\claude"
Copy-Item "$root\plugins\glance" "$market\glance" -Recurse
New-Item -ItemType Directory -Force "$market\.claude-plugin" | Out-Null
$m = Get-Content "$root\.claude-plugin\marketplace.json" -Raw | ConvertFrom-Json
$m.plugins[0].source = './glance'
[IO.File]::WriteAllText("$market\.claude-plugin\marketplace.json", ($m | ConvertTo-Json -Depth 8))
$p = Get-Content "$market\glance\.claude-plugin\plugin.json" -Raw | ConvertFrom-Json
$p.version = $version
[IO.File]::WriteAllText("$market\glance\.claude-plugin\plugin.json", ($p | ConvertTo-Json -Depth 8))

# Native STEP/IGES reader. OpenCascade (LGPL) is a build dependency; see README for where it comes from.
if ($StepFrom) {
    if (-not (Test-Path "$StepFrom\glance-step.exe")) { throw "No glance-step.exe in $StepFrom" }
    Copy-Item $StepFrom "$dist\step" -Recurse
} else {
$occt = Get-ChildItem "$root\build\deps\occt" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $occt) { throw "OpenCascade SDK not found under build\deps\occt (see README, Building)" }
python "$root\tools\build_step.py" $occt.FullName "$root\build\deps\runtime" "$dist\step"
if ($LASTEXITCODE -ne 0) { throw 'STEP reader build failed' }
}
Copy-Item "$root\licenses\*" $dist                      # third-party notices travel with the program
python "$root\tools\check_deps.py" $dist
if ($LASTEXITCODE -ne 0) { throw 'A shipped file depends on something that is not shipped (see above)' }

Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum |
    ForEach-Object { "Built $dist  ({0:N1} MB, {1} files)" -f ($_.Sum / 1MB), $_.Count }

# The installer people actually receive: one file with the folder above packed inside it.
$payload = "$root\build\payload.zip"
if (Test-Path $payload) { Remove-Item $payload -Force }
Compress-Archive -Path "$dist\*" -DestinationPath $payload -CompressionLevel Optimal
dotnet publish "$root\src\Setup\Setup.csproj" -c Release -o "$root\build\setup" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed' }
Copy-Item "$root\build\setup\Glance Setup.exe" "$root\dist\Glance Setup.exe" -Force
$version = ([xml](Get-Content "$root\src\Directory.Build.props")).Project.PropertyGroup.Version

# What a GitHub release must carry (see README, Releasing): the installer under the fixed name installed copies
# fetch, the same installer under a name carrying the version for people to download by hand, and
# version.txt = the version and the installer's SHA-256.
$release = "$root\dist\release"
if (Test-Path $release) { Remove-Item $release -Recurse -Force }
New-Item -ItemType Directory -Force $release | Out-Null
Copy-Item "$root\dist\Glance Setup.exe" "$release\Glance.Setup.exe"
Copy-Item "$release\Glance.Setup.exe" "$release\Glance-$version-Setup.exe"    # the same bytes, so one SHA-256 covers both
$hash = (Get-FileHash "$release\Glance.Setup.exe" -Algorithm SHA256).Hash
[IO.File]::WriteAllText("$release\version.txt", "$version`n$hash`n")
"Built $root\dist\Glance Setup.exe  version $version  ({0:N1} MB)" -f ((Get-Item "$root\dist\Glance Setup.exe").Length / 1MB)

# A local pre-release: the same installer, in the local-build folder beside Glance's settings, with a version.txt
# that also names the commit, so a build of the same version from another commit still counts as new.
if ($Local) {
    $data = if ($env:GLANCE_DATA_DIR) { $env:GLANCE_DATA_DIR } else { Join-Path $env:LOCALAPPDATA 'Glance' }
    $out = Join-Path $data 'local-build'
    New-Item -ItemType Directory -Force $out | Out-Null
    $commit = (git -C $root rev-parse HEAD).Trim()
    if (git -C $root status --porcelain -- src) { Write-Warning "src has uncommitted changes: the build carries commit $($commit.Substring(0,7)) all the same. Commit first so Glance can tell this build from the last one." }
    Copy-Item "$release\Glance.Setup.exe" "$out\Glance.Setup.exe" -Force
    [IO.File]::WriteAllText("$out\version.txt", "$version`n$hash`n$commit`n")
    "Local pre-release $version ($($commit.Substring(0,7))) is in $out. Glance offers it on its next start, or now: Glance.exe --update --local"
}
