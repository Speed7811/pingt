& {
	$ErrorActionPreference = 'Stop'
	$ProgressPreference = 'SilentlyContinue'

	$Product = 'Pingt'
	$ExeName = 'pingt.exe'
	$ProcessName = 'pingt'
	$Channel = '{{CHANNEL}}'
	$DownloadUrl = '{{BASE_URL}}/go/pingt-download?channel={{CHANNEL}}'
	$RequireSignature = {{REQUIRE_SIGNATURE}}
	$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Pingt'

	[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

	$tempFile = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.exe')
	$target = Join-Path $InstallDir $ExeName
	$normalizedDir = $InstallDir.TrimEnd('\')

	$running = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -like "$normalizedDir\*" })
	if ($running.Count -gt 0) {
		Write-Warning "$Product is still running. Close all $Product windows and run the installation again."
		return
	}

	try {
		Write-Host "Downloading $Product ($Channel) ..."
		$response = Invoke-WebRequest -Uri $DownloadUrl -OutFile $tempFile -PassThru -UseBasicParsing

		$digest = [string]($response.Headers['Repr-Digest'] | Select-Object -First 1)
		if ($digest -match 'sha-256=:([A-Za-z0-9+/=]+):') {
			$expected = ([BitConverter]::ToString([Convert]::FromBase64String($Matches[1])) -replace '-', '').ToLowerInvariant()
		} else {
			throw 'The download did not include a Repr-Digest header.'
		}

		$actual = (Get-FileHash -Path $tempFile -Algorithm SHA256).Hash.ToLowerInvariant()
		if ($actual -ne $expected) {
			throw "Checksum mismatch: expected $expected, got $actual."
		}
		Write-Host "Checksum verified: $actual"

		if ($RequireSignature) {
			$signature = Get-AuthenticodeSignature -FilePath $tempFile
			if ($signature.Status -ne 'Valid') {
				throw "The signature is not valid: $($signature.Status)."
			}
			Write-Host "Signature verified: $($signature.SignerCertificate.Subject)"
		}

		New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
		try {
			Move-Item -Path $tempFile -Destination $target -Force
		} catch {
			Write-Warning "$target could not be replaced: $($_.Exception.Message)"
			Write-Warning "Close all $Product windows and run the installation again."
			return
		}
	} finally {
		if (Test-Path -LiteralPath $tempFile) {
			Remove-Item -LiteralPath $tempFile -Force
		}
	}

	$environmentKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
	try {
		$pathKind = [Microsoft.Win32.RegistryValueKind]::ExpandString
		if ($environmentKey.GetValueNames() -contains 'Path') {
			$pathKind = $environmentKey.GetValueKind('Path')
		}
		$userPath = [string]$environmentKey.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
		$otherEntries = @($userPath -split ';' | Where-Object { $_ -ne '' -and [Environment]::ExpandEnvironmentVariables($_.Trim().Trim('"')).TrimEnd('\') -ne $normalizedDir })
		$newUserPath = (@($InstallDir) + $otherEntries) -join ';'
		if ($newUserPath -ne $userPath) {
			$environmentKey.SetValue('Path', $newUserPath, $pathKind)
			if (-not ('SpeedSoft.Environment' -as [type])) {
				Add-Type -Namespace SpeedSoft -Name Environment -MemberDefinition '[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)] public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);'
			}
			$result = [UIntPtr]::Zero
			[SpeedSoft.Environment]::SendMessageTimeout([IntPtr]0xffff, 0x1a, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$result) | Out-Null
			Write-Host "Put $InstallDir first in the user PATH."
		}
	} finally {
		$environmentKey.Close()
	}

	$machineDirs = @(([string][Environment]::GetEnvironmentVariable('Path', 'Machine')) -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { [Environment]::ExpandEnvironmentVariables($_.Trim().Trim('"')).TrimEnd('\') })
	$userDirs = @(([string][Environment]::GetEnvironmentVariable('Path', 'User')) -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { [Environment]::ExpandEnvironmentVariables($_.Trim().Trim('"')).TrimEnd('\') })
	$sessionEntries = New-Object 'System.Collections.Generic.List[string]'
	$inserted = $false
	foreach ($entry in @($env:Path -split ';' | Where-Object { $_ -ne '' })) {
		$expanded = [Environment]::ExpandEnvironmentVariables($entry.Trim().Trim('"')).TrimEnd('\')
		if ($expanded -eq $normalizedDir) {
			continue
		}
		if (-not $inserted -and $userDirs -contains $expanded -and $machineDirs -notcontains $expanded) {
			$sessionEntries.Add($InstallDir)
			$inserted = $true
		}
		$sessionEntries.Add($entry)
	}
	if (-not $inserted) {
		$sessionEntries.Add($InstallDir)
	}
	$env:Path = $sessionEntries -join ';'

	Write-Host "$Product installed to $target"
	& $target -v

	$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
	$userProfileRoot = $env:USERPROFILE.TrimEnd('\') + '\'

	$searchEntries = @(([string][Environment]::GetEnvironmentVariable('Path', 'Machine')) -split ';') + @(([string][Environment]::GetEnvironmentVariable('Path', 'User')) -split ';')
	$installations = New-Object 'System.Collections.Generic.List[string]'
	foreach ($entry in $searchEntries) {
		$dir = [Environment]::ExpandEnvironmentVariables($entry.Trim().Trim('"')).TrimEnd('\')
		if ($dir -eq '') {
			continue
		}
		$file = $dir + '\' + $ExeName
		if ([IO.File]::Exists($file) -and -not ($installations -contains $file)) {
			$installations.Add($file)
		}
	}

	$blocking = New-Object 'System.Collections.Generic.List[string]'
	foreach ($file in $installations) {
		if ($file -eq $target) {
			break
		}
		$blocking.Add($file)
	}

	foreach ($file in @($installations | Where-Object { $_ -ne $target })) {
		$hidesNewVersion = $blocking -contains $file
		$inUserProfile = $file.StartsWith($userProfileRoot, [StringComparison]::OrdinalIgnoreCase)
		$fileDir = $file.Substring(0, $file.LastIndexOf('\'))
		$chocolateyRoot = $null
		foreach ($candidate in @(($fileDir -replace '\\bin$', ''), ($fileDir -replace '\\lib\\pingt\\tools$', ''))) {
			if ($candidate -ne $fileDir -and ([IO.File]::Exists($candidate + '\choco.exe') -or [IO.File]::Exists($candidate + '\bin\choco.exe'))) {
				$chocolateyRoot = $candidate
			}
		}

		$source = $null
		$needsAdmin = -not $inUserProfile
		if ($file -like '*\WinGet\Links\*' -or $file -like '*\WinGet\Packages\*') {
			$source = 'WinGet'
			if ($inUserProfile) {
				$command = 'winget uninstall --id Speed-Soft.Pingt --exact --scope user'
			} else {
				$command = 'winget uninstall --id Speed-Soft.Pingt --exact --scope machine'
			}
		} elseif ($chocolateyRoot) {
			$source = 'Chocolatey'
			$command = 'choco uninstall pingt'
		} else {
			$command = "Remove-Item -LiteralPath '$file'"
		}

		Write-Host ''
		if ($source) {
			Write-Host "$Product is also installed via $source."
			if ($hidesNewVersion) {
				Write-Host "  The 'pingt' command starts that version instead of the one just installed."
				Write-Host '  To use the new version, uninstall it.'
			} else {
				Write-Host "  The 'pingt' command starts the version just installed."
				Write-Host '  If you no longer need the other version, uninstall it.'
			}
		} else {
			Write-Host "Another $ExeName was found at $file."
			if ($hidesNewVersion) {
				Write-Host "  The 'pingt' command starts that file instead of the version just installed."
				Write-Host '  To use the new version, delete that file.'
			} else {
				Write-Host "  The 'pingt' command starts the version just installed."
				Write-Host '  If you no longer need that file, delete it.'
			}
		}
		if (-not $needsAdmin) {
			Write-Host '  Run this command (no administrator rights required):'
		} elseif ($isAdmin) {
			Write-Host '  Run this command (administrator rights required; this console has them):'
		} else {
			Write-Host '  Run this command in a console opened as administrator:'
		}
		Write-Host "    $command"
	}
}
