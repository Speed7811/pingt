$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition

$packageArgs = @{
  packageName  = $env:ChocolateyPackageName
  fileFullPath = Join-Path $toolsDir 'pingt.exe'
  url          = 'https://www.speed-soft.de/files/pingt/{Version}/pingt.exe'
  checksum     = '{Sha256}'
  checksumType = 'sha256'
}

Get-ChocolateyWebFile @packageArgs

$pathScope = if (Test-ProcessAdminRights) { 'Machine' } else { 'User' }
Install-ChocolateyPath -PathToInstall $toolsDir -PathType $pathScope

Uninstall-BinFile -Name 'pingt' -Path $packageArgs.fileFullPath
