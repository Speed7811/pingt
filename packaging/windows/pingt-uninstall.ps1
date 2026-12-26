& {
	$ErrorActionPreference = 'Stop'

	$Product = 'Pingt'
	$ExeName = 'pingt.exe'
	$ProcessName = 'pingt'
	$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Pingt'
	$FeedbackUrl = '{{BASE_URL}}/go/pingt-feedback?uninstalled=1'

	$normalizedDir = $InstallDir.TrimEnd('\')
	$target = Join-Path $InstallDir $ExeName
	$version = ''
	$removedFiles = $false
	$removedPath = $false

	if (Test-Path -LiteralPath $InstallDir) {
		$running = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -like "$normalizedDir\*" })
		if ($running.Count -gt 0) {
			Write-Warning "$Product is still running. Close all $Product windows and run the uninstall again."
			return
		}

		if (Test-Path -LiteralPath $target) {
			$version = [string](Get-Item -LiteralPath $target).VersionInfo.ProductVersion
		}

		try {
			Remove-Item -LiteralPath $InstallDir -Recurse -Force
		} catch {
			Write-Warning "$InstallDir could not be removed: $($_.Exception.Message)"
			Write-Warning "Close all $Product windows and run the uninstall again."
			return
		}
		$removedFiles = $true
		Write-Host "Removed $InstallDir"
	}

	$environmentKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
	try {
		if ($environmentKey.GetValueNames() -contains 'Path') {
			$kind = $environmentKey.GetValueKind('Path')
			$userPath = [string]$environmentKey.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
			$entries = @($userPath -split ';')
			$remaining = @($entries | Where-Object { [Environment]::ExpandEnvironmentVariables($_).TrimEnd('\') -ne $normalizedDir })
			if ($remaining.Count -ne $entries.Count) {
				$environmentKey.SetValue('Path', ($remaining -join ';'), $kind)
				if (-not ('SpeedSoft.Environment' -as [type])) {
					Add-Type -Namespace SpeedSoft -Name Environment -MemberDefinition '[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)] public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);'
				}
				$result = [UIntPtr]::Zero
				[SpeedSoft.Environment]::SendMessageTimeout([IntPtr]0xffff, 0x1a, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$result) | Out-Null
				$removedPath = $true
				Write-Host "Removed $InstallDir from the user PATH."
			}
		}
	} finally {
		$environmentKey.Close()
	}

	$env:Path = (@($env:Path -split ';' | Where-Object { [Environment]::ExpandEnvironmentVariables($_).TrimEnd('\') -ne $normalizedDir }) -join ';')

	if ($removedFiles -or $removedPath) {
		Write-Host "$Product was uninstalled."
	} else {
		Write-Host "$Product is not installed in $InstallDir. Nothing to remove."
	}

	if ($removedFiles -or $removedPath) {
		$feedback = $FeedbackUrl
		if ($version -ne '') {
			$feedback += '&version=' + [Uri]::EscapeDataString($version)
		}
		Write-Host ''
		Write-Host "Tell us why you uninstalled $Product`: $feedback"
	}
}
