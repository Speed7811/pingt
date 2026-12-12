$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition

$pathScope = if (Test-ProcessAdminRights) { 'Machine' } else { 'User' }
Uninstall-ChocolateyPath -PathToUninstall $toolsDir -PathType $pathScope
