<#
.SYNOPSIS
    Creates the release keystore this project signs its APKs with, and prints the
    two secrets the CI needs.

.DESCRIPTION
    Run this once, on your own machine. The keystore it writes is the identity of
    the app: every future APK must be signed with this same file, or Android will
    refuse to install it over an existing copy with
    INSTALL_FAILED_UPDATE_INCOMPATIBLE (which some OEM installers show as a vague
    "certificate missing" error).

    Why this exists: the CI used to sign with a debug keystore that it regenerated
    on every run, so every release had a different certificate. Upgrading meant
    uninstalling first, which also deletes the save data.

    The file this produces is gitignored. It must never be committed: anyone who
    has it can build an APK that Android will accept as an update to yours.

.PARAMETER Path
    Where to write the keystore. Defaults to signing/duckgame-release.jks next to
    the repository root, which .gitignore already excludes.

.PARAMETER Alias
    Key alias inside the keystore. Defaults to duckgame.

.PARAMETER ValidityDays
    Certificate lifetime. The default (10000 days, ~27 years) is what the Android
    documentation recommends for release keys: Play Store requires the key to
    outlive the app, and an expired key cannot sign installable updates.

.EXAMPLE
    pwsh -File scripts/make-keystore.ps1

    Interactive. Prompts for the passwords so they never reach the shell history,
    writes the keystore, then prints the two values to paste into GitHub.
#>
[CmdletBinding()]
param(
    [string] $Path,
    [string] $Alias = 'duckgame',
    [int] $ValidityDays = 10000
)

$ErrorActionPreference = 'Stop'

# Resolved here rather than in the param default: $PSScriptRoot is not reliably
# populated while parameter defaults are being evaluated.
if ([string]::IsNullOrWhiteSpace($Path)) {
    $Path = Join-Path (Split-Path -Parent $PSScriptRoot) 'signing\duckgame-release.jks'
}

function Find-KeyTool {
    # keytool ships with the JDK. Prefer JAVA_HOME, then the Android Studio bundled
    # JBR (which is present on a machine that can build this project), then PATH.
    if ($env:JAVA_HOME) {
        $candidate = Join-Path $env:JAVA_HOME 'bin\keytool.exe'
        if (Test-Path $candidate) { return $candidate }
        $candidate = Join-Path $env:JAVA_HOME 'bin\keytool'
        if (Test-Path $candidate) { return $candidate }
    }

    $jbr = 'C:\Program Files\Android\Android Studio\jbr\bin\keytool.exe'
    if (Test-Path $jbr) { return $jbr }

    $onPath = Get-Command keytool -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }

    throw "keytool not found. Set JAVA_HOME to a JDK 17 install, or install Android Studio."
}

$keytool = Find-KeyTool
Write-Host "Using keytool: $keytool"

$resolved = [System.IO.Path]::GetFullPath($Path)
$dir = Split-Path -Parent $resolved
if (-not (Test-Path $dir)) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Write-Host "Created $dir"
}

if (Test-Path $resolved) {
    # Overwriting a keystore silently would change the app's identity and break
    # every installed copy, so refuse rather than ask.
    throw "A keystore already exists at $resolved. Refusing to overwrite: replacing it would change the app's signing identity and make existing installs un-updatable. Delete it yourself if that is really what you want."
}

Write-Host ""
Write-Host "You will be asked for two passwords:" -ForegroundColor Cyan
Write-Host "  - the store password (protects the keystore file)"
Write-Host "  - the key password (press Enter to reuse the store password)"
Write-Host ""
Write-Host "Use the same value for both: the CI only distinguishes them so that a" -ForegroundColor DarkGray
Write-Host "future rotation can set them apart, and one password is one less thing" -ForegroundColor DarkGray
Write-Host "to lose." -ForegroundColor DarkGray
Write-Host ""

& $keytool -genkeypair `
    -keystore $resolved `
    -alias $Alias `
    -keyalg RSA `
    -keysize 4096 `
    -validity $ValidityDays `
    -dname "CN=Duck Game Rebuilt Android, OU=Port, O=DuckGameRebuilt, L=Unknown, ST=Unknown, C=US"

if ($LASTEXITCODE -ne 0) {
    throw "keytool failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path $resolved)) {
    throw "keytool reported success but $resolved does not exist"
}

Write-Host ""
Write-Host "Keystore written to: $resolved" -ForegroundColor Green
Write-Host "Alias: $Alias" -ForegroundColor Green
Write-Host ""

# Base64 for the secret. Written next to the keystore so it can be copied into
# GitHub without a second command; it is as sensitive as the keystore itself.
$b64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($resolved))
$b64Path = [System.IO.Path]::ChangeExtension($resolved, '.b64')
[System.IO.File]::WriteAllText($b64Path, $b64, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Base64 copy written to: $b64Path" -ForegroundColor Green
Write-Host ""
Write-Host "=" * 78 -ForegroundColor Yellow
Write-Host " Add these three repository secrets" -ForegroundColor Yellow
Write-Host " GitHub -> Settings -> Secrets and variables -> Actions -> New repository secret" -ForegroundColor Yellow
Write-Host "=" * 78 -ForegroundColor Yellow
Write-Host ""
Write-Host "  ANDROID_KEYSTORE_BASE64"
Write-Host "      the entire contents of $b64Path" -ForegroundColor DarkGray
Write-Host ""
Write-Host "  ANDROID_KEYSTORE_PASSWORD"
Write-Host "      the store password you just typed"
Write-Host ""
Write-Host "  ANDROID_KEY_ALIAS"
Write-Host "      $Alias"
Write-Host ""
Write-Host "The key password is not a separate secret: this script asks keytool to" -ForegroundColor DarkGray
Write-Host "reuse the store password, and the workflow passes the same value for both." -ForegroundColor DarkGray
Write-Host ""
Write-Host "IMPORTANT: once an APK signed with this key is published, losing the" -ForegroundColor Red
Write-Host "keystore means no installed copy can ever be updated again -- only" -ForegroundColor Red
Write-Host "uninstalled (which deletes save data). Back up both files somewhere safe." -ForegroundColor Red
Write-Host ""
Write-Host "After adding the secrets, delete the two local files if you like; the CI" -ForegroundColor DarkGray
Write-Host "only needs the base64, and keeping fewer copies of a private key is better." -ForegroundColor DarkGray
