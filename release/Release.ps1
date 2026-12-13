[CmdletBinding()]
param(
    [ValidateSet('Upload', 'winget', 'chocolatey')]
    [string]$SaveSecret,
    [switch]$PackagesOnly,
    [string]$Repository = 'Speed7811/pingt',
    [string]$Branch = 'main',
    [string]$Workflow = 'build.yml',
    [string]$ArtifactName = 'pingt-win-x64',
    [string]$ProjectFile = 'src/Pingt/Pingt.csproj',
    [string]$UploadUrl = 'https://api.speed-soft.de/v1/upload',
    [string]$JsignVersion = '7.6',
    [string]$JsignSha256 = '6cf58aa080e7ff82656f320cff8d4a3bff30408df8766806dcba3740dd839fa5',
    [string]$JsignFolder = (Join-Path $env:LOCALAPPDATA 'Speed-Soft\CodeSigning'),
    [string]$UploadTokenFile = (Join-Path $env:LOCALAPPDATA 'Speed-Soft\Pingt\ReleaseUploadToken.dpapi'),
    [string]$WingetTokenFile = (Join-Path $env:LOCALAPPDATA 'Speed-Soft\winget\GitHubToken.dpapi'),
    [string]$WingetTokenScope = 'public_repo',
    [string]$ChocolateyApiKeyFile = (Join-Path $env:LOCALAPPDATA 'Speed-Soft\chocolatey\ApiKey.dpapi'),
    [string]$WingetTemplateFolder = 'packaging/winget',
    [string]$WingetPackageIdentifier = 'Speed-Soft.Pingt',
    [string]$ChocolateyTemplateFolder = 'packaging/chocolatey',
    [string]$ChocolateyPushSource = 'https://push.chocolatey.org/',
    [string]$WorkFolder = (Join-Path ([System.IO.Path]::GetTempPath()) 'pingt-release')
)

$ErrorActionPreference = 'Stop'

$Secrets = [ordered]@{
    Upload     = @{ File = $UploadTokenFile; Description = 'Upload token of the release channel' }
    winget     = @{ File = $WingetTokenFile; Description = "GitHub token for wingetcreate (classic, only $WingetTokenScope)" }
    chocolatey = @{ File = $ChocolateyApiKeyFile; Description = 'Chocolatey API key' }
}

function Exit-WithMessage([string]$Message) {
    Write-Host $Message -ForegroundColor Red
    exit 1
}

function Test-Confirmation([string]$Question) {
    (Read-Host -Prompt "$Question [y/N]") -eq 'y'
}

function Confirm-Step([string]$Question) {
    if (-not (Test-Confirmation $Question)) {
        Exit-WithMessage 'Cancelled.'
    }
}

function Invoke-GitHub {
    $Output = & gh @args
    if ($LASTEXITCODE -ne 0) {
        Exit-WithMessage "Failed: gh $($args -join ' ')"
    }
    $Output -join "`n"
}

function Read-Secret([string]$File) {
    $SecureSecret = Get-Content -LiteralPath $File | ConvertTo-SecureString
    [System.Net.NetworkCredential]::new('', $SecureSecret).Password
}

function Assert-WingetToken([string]$Token) {
    $env:GH_TOKEN = $Token
    try {
        $Output = (& gh api user --include) -join "`n"
        $ExitCode = $LASTEXITCODE
    } finally {
        Remove-Item -Path Env:GH_TOKEN -ErrorAction SilentlyContinue
    }
    if ($ExitCode -ne 0) {
        Exit-WithMessage 'GitHub rejects the winget token, create a new one and run: Release.bat -SaveSecret winget'
    }
    if ($Output -notmatch '(?im)^X-Oauth-Scopes:[ \t]*(.*)$') {
        Exit-WithMessage 'The winget token is not a classic token, create a classic one and run: Release.bat -SaveSecret winget'
    }
    $Scopes = @($Matches[1].Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($Scopes.Count -ne 1 -or $Scopes[0] -ne $WingetTokenScope) {
        Exit-WithMessage "The winget token must have only the scope $WingetTokenScope, it has: $(if ($Scopes) { $Scopes -join ', ' } else { 'none' })"
    }
}

function Get-Sha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-TagCommit([string]$Tag) {
    $Refs = Invoke-GitHub api "repos/$Repository/git/matching-refs/tags/$Tag" | ConvertFrom-Json
    $TagRef = $Refs | Where-Object ref -eq "refs/tags/$Tag"
    if ($TagRef) {
        $TagRef.object.sha
    }
}

function Save-PackageFiles([string]$TemplateFolder, [string]$Destination, [hashtable]$Values) {
    $Tree = Invoke-GitHub api "repos/$Repository/git/trees/$($Commit)?recursive=1" | ConvertFrom-Json
    if ($Tree.truncated) {
        Exit-WithMessage "The file list of $Commit is incomplete."
    }
    $Entries = @($Tree.tree | Where-Object { $_.type -eq 'blob' -and $_.path.StartsWith("$TemplateFolder/") })
    if ($Entries.Count -eq 0) {
        Exit-WithMessage "No templates in $TemplateFolder at $Commit."
    }
    foreach ($Entry in $Entries) {
        $Content = Invoke-GitHub api "repos/$Repository/git/blobs/$($Entry.sha)" --jq '.content'
        $Text = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String(($Content -replace '\s', '')))
        foreach ($Name in $Values.Keys) {
            $Text = $Text.Replace("{$Name}", $Values[$Name])
        }
        if ($Text -match '\{(Version|Sha256)\}') {
            Exit-WithMessage "Placeholder $($Matches[0]) left in $($Entry.path)."
        }
        $RelativePath = $Entry.path.Substring($TemplateFolder.Length + 1).Replace('/', '\')
        $Target = Join-Path $Destination $RelativePath
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Target) | Out-Null
        [System.IO.File]::WriteAllText($Target, $Text, [System.Text.UTF8Encoding]::new($false))
    }
}

function New-Packages([string]$Sha256, [string]$PackageFolder) {
    if (Test-Path -LiteralPath $PackageFolder) {
        Remove-Item -LiteralPath $PackageFolder -Recurse -Force
    }
    $WingetFolder = Join-Path $PackageFolder 'winget'
    $ChocolateyFolder = Join-Path $PackageFolder 'chocolatey'
    Save-PackageFiles $WingetTemplateFolder $WingetFolder @{ Version = $Version; Sha256 = $Sha256.ToUpperInvariant() }
    Save-PackageFiles $ChocolateyTemplateFolder $ChocolateyFolder @{ Version = $Version; Sha256 = $Sha256.ToLowerInvariant() }

    $ConsoleOutputEncoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    try {
        & winget validate --manifest $WingetFolder | Out-Host
        $ValidateExitCode = $LASTEXITCODE
    } finally {
        [Console]::OutputEncoding = $ConsoleOutputEncoding
    }
    if ($ValidateExitCode -ne 0) {
        Exit-WithMessage "winget validate failed: $WingetFolder"
    }
    $Nuspec = Get-ChildItem -LiteralPath $ChocolateyFolder -Filter '*.nuspec' -Recurse | Select-Object -First 1
    & choco pack $Nuspec.FullName --output-directory $ChocolateyFolder --limit-output | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Exit-WithMessage "choco pack failed: $ChocolateyFolder"
    }
    [pscustomobject]@{
        WingetFolder = $WingetFolder
        ChocolateyPackage = (Get-ChildItem -LiteralPath $ChocolateyFolder -Filter '*.nupkg' | Select-Object -First 1).FullName
    }
}

function Submit-Packages($Packages, [bool]$Published) {
    Write-Host ''
    Write-Host "winget:     $($Packages.WingetFolder)"
    Write-Host "Chocolatey: $($Packages.ChocolateyPackage)"
    if (-not $Published -and -not (Test-Confirmation "Published $Version in the CMS?")) {
        Exit-WithMessage "Publish $Version in the CMS, then run: Release.bat -PackagesOnly"
    }
    if (Test-Confirmation "Submit $WingetPackageIdentifier $Version to winget?") {
        $env:WINGET_CREATE_GITHUB_TOKEN = Read-Secret $WingetTokenFile
        try {
            & wingetcreate submit --prtitle "New version: $WingetPackageIdentifier version $Version" $Packages.WingetFolder
            $SubmitExitCode = $LASTEXITCODE
        } finally {
            Remove-Item -Path Env:WINGET_CREATE_GITHUB_TOKEN -ErrorAction SilentlyContinue
        }
        if ($SubmitExitCode -ne 0) {
            Exit-WithMessage 'wingetcreate submit failed.'
        }
    }
    if (Test-Confirmation "Push $(Split-Path -Leaf $Packages.ChocolateyPackage) to Chocolatey?") {
        & choco push $Packages.ChocolateyPackage --source $ChocolateyPushSource --api-key (Read-Secret $ChocolateyApiKeyFile)
        if ($LASTEXITCODE -ne 0) {
            Exit-WithMessage 'choco push failed.'
        }
    }
}

if ($SaveSecret) {
    $Secret = $Secrets[$SaveSecret]
    $SecureSecret = Read-Host -Prompt $Secret.Description -AsSecureString
    if ($SecureSecret.Length -eq 0) {
        Exit-WithMessage 'Nothing entered.'
    }
    if ($SaveSecret -eq 'winget') {
        Assert-WingetToken ([System.Net.NetworkCredential]::new('', $SecureSecret).Password)
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Secret.File) | Out-Null
    $SecureSecret | ConvertFrom-SecureString | Set-Content -LiteralPath $Secret.File -Encoding Ascii
    Write-Host "Saved: $($Secret.File)"
    exit 0
}

foreach ($Command in @('gh', 'java', 'curl.exe', 'winget', 'wingetcreate', 'choco')) {
    if (-not (Get-Command $Command -ErrorAction SilentlyContinue)) {
        Exit-WithMessage "Not found: $Command"
    }
}
foreach ($Name in $Secrets.Keys) {
    if (-not (Test-Path -LiteralPath $Secrets[$Name].File)) {
        Exit-WithMessage "Missing $($Secrets[$Name].Description), run first: Release.bat -SaveSecret $Name"
    }
}
Assert-WingetToken (Read-Secret $WingetTokenFile)

$Commit = Invoke-GitHub api "repos/$Repository/commits/$Branch" --jq '.sha'
$ShortCommit = $Commit.Substring(0, 7)
$Subject = (Invoke-GitHub api "repos/$Repository/commits/$Commit" --jq '.commit.message').Split("`n")[0]

$Project = Invoke-GitHub api -H 'Accept: application/vnd.github.raw+json' "repos/$Repository/contents/$($ProjectFile)?ref=$Commit"
if ($Project -notmatch '<Version>(\d+(\.\d+){0,3})</Version>') {
    Exit-WithMessage "No version found in $ProjectFile."
}
$Version = $Matches[1]
$Tag = "v$Version"
$ExpectedVersion = "$Version+$ShortCommit"
$Folder = Join-Path $WorkFolder $Version
$Exe = Join-Path $Folder 'pingt.exe'
$Response = Join-Path $Folder 'upload-response.json'

if ($PackagesOnly) {
    foreach ($File in @($Exe, $Response)) {
        if (-not (Test-Path -LiteralPath $File)) {
            Exit-WithMessage "Not found: $File"
        }
    }
    if ((Get-AuthenticodeSignature -LiteralPath $Exe).Status -ne 'Valid') {
        Exit-WithMessage "Signature not valid: $Exe"
    }
    $Result = Get-Content -LiteralPath $Response -Raw | ConvertFrom-Json
    if ($Result.sha256 -ne (Get-Sha256 $Exe)) {
        Exit-WithMessage "$Exe is not the uploaded file."
    }
    Write-Host "Packages of $Version with the uploaded file $($Result.sha256)"
    $Packages = New-Packages $Result.sha256 (Join-Path $Folder 'packages')
    Submit-Packages $Packages ($Result.status -ne 'draft')
    exit 0
}

Write-Host "Release $Version from $ShortCommit $Subject"
New-Packages ('0' * 64) (Join-Path $WorkFolder "$Version-check") | Out-Null

$TagCommit = Get-TagCommit $Tag
if ($TagCommit) {
    if ($TagCommit -ne $Commit) {
        Exit-WithMessage "$Tag already points to $TagCommit, not to $Branch ($Commit)."
    }
    Write-Host "$Tag already points to $ShortCommit."
} else {
    Confirm-Step "Create tag $Tag on $($ShortCommit)?"
    Invoke-GitHub api "repos/$Repository/git/refs" -f "ref=refs/tags/$Tag" -f "sha=$Commit" | Out-Null
}

$Runs = Invoke-GitHub run list -R $Repository --workflow $Workflow --commit $Commit --limit 20 --json 'databaseId,headBranch,conclusion' | ConvertFrom-Json
$Run = $Runs | Where-Object { $_.headBranch -eq $Tag -and $_.conclusion -eq 'success' } | Select-Object -First 1
if ($Run) {
    $RunId = $Run.databaseId
    Write-Host "Using the successful build run $RunId."
} else {
    $KnownRunIds = @($Runs | ForEach-Object { $_.databaseId })
    Invoke-GitHub workflow run $Workflow -R $Repository --ref $Tag | Out-Null
    $RunId = $null
    for ($Attempt = 0; $Attempt -lt 30 -and -not $RunId; $Attempt++) {
        Start-Sleep -Seconds 4
        $Runs = Invoke-GitHub run list -R $Repository --workflow $Workflow --commit $Commit --limit 20 --json 'databaseId,headBranch,conclusion' | ConvertFrom-Json
        $Run = $Runs | Where-Object { $KnownRunIds -notcontains $_.databaseId } | Select-Object -First 1
        if ($Run) {
            $RunId = $Run.databaseId
        }
    }
    if (-not $RunId) {
        Exit-WithMessage "The build run for $Tag did not start."
    }
    & gh run watch $RunId -R $Repository --exit-status --interval 15
    if ($LASTEXITCODE -ne 0) {
        Exit-WithMessage "Build run failed: https://github.com/$Repository/actions/runs/$RunId"
    }
}

if (Test-Path -LiteralPath $Folder) {
    Remove-Item -LiteralPath $Folder -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $Folder | Out-Null
Invoke-GitHub run download $RunId -R $Repository -n $ArtifactName -D $Folder | Out-Null

$ChecksumFile = Join-Path $Folder 'pingt.exe.sha256'
foreach ($File in @($Exe, $ChecksumFile)) {
    if (-not (Test-Path -LiteralPath $File)) {
        Exit-WithMessage "Not found: $File"
    }
}
$BuildHash = Get-Sha256 $Exe
$ExpectedBuildHash = ((Get-Content -LiteralPath $ChecksumFile -Raw).Trim() -split '\s+')[0]
if ($BuildHash -ne $ExpectedBuildHash) {
    Exit-WithMessage "Checksum mismatch: $BuildHash instead of $ExpectedBuildHash"
}
$ExeVersion = ((& $Exe -v) | Out-String).Trim().TrimStart('v')
if ($ExeVersion -ne $ExpectedVersion) {
    Exit-WithMessage "pingt -v shows $ExeVersion instead of $ExpectedVersion."
}
if ((Get-AuthenticodeSignature -LiteralPath $Exe).Status -ne 'NotSigned') {
    Exit-WithMessage "Already signed: $Exe"
}

$JsignJar = Join-Path $JsignFolder "jsign-$JsignVersion.jar"
if (-not (Test-Path -LiteralPath $JsignJar)) {
    New-Item -ItemType Directory -Force -Path $JsignFolder | Out-Null
    $JsignDownload = "$JsignJar.download"
    & curl.exe --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --output $JsignDownload "https://github.com/ebourg/jsign/releases/download/$JsignVersion/jsign-$JsignVersion.jar"
    if ($LASTEXITCODE -ne 0) {
        Exit-WithMessage "Download of jsign $JsignVersion failed."
    }
    $JsignDownloadHash = Get-Sha256 $JsignDownload
    if ($JsignDownloadHash -ne $JsignSha256) {
        Remove-Item -LiteralPath $JsignDownload
        Exit-WithMessage "Download of jsign $JsignVersion has the checksum $JsignDownloadHash instead of $JsignSha256."
    }
    Move-Item -LiteralPath $JsignDownload -Destination $JsignJar
}
if ((Get-Sha256 $JsignJar) -ne $JsignSha256) {
    Exit-WithMessage "Unexpected checksum: $JsignJar"
}

& (Join-Path $PSScriptRoot 'Sign.ps1') -JsignJar $JsignJar -Files $Exe
if ($LASTEXITCODE -ne 0) {
    Exit-WithMessage 'Signing failed.'
}
if ((Get-AuthenticodeSignature -LiteralPath $Exe).Status -ne 'Valid') {
    Exit-WithMessage "Signature not valid: $Exe"
}

$SignedHash = Get-Sha256 $Exe
Write-Host ''
Write-Host "Version: $ExpectedVersion"
Write-Host "File:    $Exe"
Write-Host ('Size:    {0:N0} bytes' -f (Get-Item -LiteralPath $Exe).Length)
Write-Host "SHA256:  $SignedHash"
Confirm-Step "Upload to the release channel ($UploadUrl)?"

$CurlArguments = @(
    '--silent', '--show-error', '--proto', '=https',
    '--request', 'PUT', '--data-binary', "@$Exe",
    '--header', 'Content-Type: application/octet-stream',
    '--header', "Authorization: Bearer $(Read-Secret $UploadTokenFile)",
    '--header', "X-Version: $ExpectedVersion",
    '--header', "X-Filename: $(Split-Path -Leaf $Exe)",
    '--header', "X-Content-SHA256: $SignedHash",
    '--output', $Response, '--write-out', '%{http_code}',
    $UploadUrl
)
try {
    $Status = & curl.exe @CurlArguments
} finally {
    $CurlArguments = $null
}
if (Test-Path -LiteralPath $Response) {
    Get-Content -LiteralPath $Response
    Write-Host ''
}
if ($Status -ne '201') {
    Exit-WithMessage "Upload failed with HTTP status $Status, details in the CMS log."
}

$Result = Get-Content -LiteralPath $Response -Raw | ConvertFrom-Json
if ($Result.status -eq 'draft') {
    Write-Host "Uploaded as draft: add the release notes in the CMS and publish $Version there." -ForegroundColor Green
} else {
    Write-Host "Uploaded and published: $($Result.file)" -ForegroundColor Green
}

$Packages = New-Packages $SignedHash (Join-Path $Folder 'packages')
Submit-Packages $Packages ($Result.status -ne 'draft')
