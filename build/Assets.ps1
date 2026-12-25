function Read-InputList([string]$Name, [int]$Count) {
    $items = [IO.File]::ReadAllLines("$PSScriptRoot/$Name")
    if ($items.Length -ne $Count) { throw "Invalid manifest length in $Name" }
    $unique = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $logical = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($item in $items) {
        $parts = $item.Split([char]9)
        $path = $parts[0]
        if ($path -notmatch '^[a-zA-Z0-9_-]+(?:[./+ -][a-zA-Z0-9_+-]+)*$' -or !$unique.Add($path)) {
            throw "Invalid or duplicate input in $Name ($path)"
        }
        if ($Name -eq 'embedded.tsv') {
            if ($parts.Length -ne 2 -or !$logical.Add($parts[1]) -or $parts[1] -cnotmatch '^(RefitRoomR1|RefitWeapon|Gfl2\.ElmoAudio)\.[A-Za-z0-9_-]+\.(png|tsv)$') {
                throw "Invalid embedded resource name for $path"
            }
        } elseif ($Name -eq 'runtime.txt' -and ($path -cnotmatch '^(DestroyerAppearance|Gfl2MainMenuOverhaul)/' -or
                $path -match '\.(dll|exe|pdb|ini|cfg|ps1|cmd|bat|cs|log|rsp|zip|pak)$')) {
            throw "Invalid runtime entry $path"
        } elseif ($parts.Length -ne 1) { throw "Unexpected column in $Name" }
    }
    return $items
}

function Test-InputGroup([string]$Group, [string]$Root, [string[]]$Names) {
    $missing = [Collections.Generic.List[string]]::new()
    foreach ($item in $Names) {
        $path = $item.Split([char]9)[0]
        $file = [IO.FileInfo]::new((Join-Path $Root $path))
        if (!$file.Exists -or $file.Length -eq 0) { $missing.Add($path); continue }
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked input $Group/$path" }
        if ($Group -eq 'Generated') {
            if ($path -cnotmatch '^[A-Za-z0-9.]+\.cs$') { throw "Invalid generated name $path" }
            $contract = @(Get-ChildItem -LiteralPath "$PSScriptRoot/contracts" -File -Recurse -Filter $path)
            if ($contract.Count -ne 1) { throw "Missing or ambiguous contract for $path" }
            if ((Get-FileHash -LiteralPath $file.FullName).Hash -eq (Get-FileHash -LiteralPath $contract[0].FullName).Hash) {
                throw "Replace the compile-only contract with real generated data in $Group/$path"
            }
        } elseif ($Group -eq 'Runtime' -and $path.EndsWith('.json')) {
            $text = [IO.File]::ReadAllText($file.FullName)
            if ($text -match '(?i)\b[a-z]:[\\/]|file://|[\\/]Users[\\/]|[\\/]AppData[\\/]|"(?:profileId|accountId|userId|playerId|steamId|nickname|userName|email|lastUsed|lastPlayed|selectedTrack|selectedSkin|selectedCharacter|outfitHistory|adjutantCharacterId|capturedKitJson|capturedWeaponJson|configPath|savePath|installPath)"\s*:') {
                throw "Local configuration or private data in $Group/$path"
            }
            if ($path -match '/(rig-policy|tactical\.policy|tactical_glasses\.policy)\.json$' -and
                ($text | ConvertFrom-Json).PSObject.Properties['source']) {
                throw "Provide a clean policy without the source field in $Group/$path"
            }
        }
    }
    if ($missing.Count) {
        Write-Warning "$Group - $($missing.Count) missing or empty. First missing paths follow."
        $missing | Select-Object -First 8 | ForEach-Object { Write-Host "  $Group/$_" }
    } else { Write-Host "$Group - $($Names.Count) inputs present" }
    return $missing.Count
}

function Copy-RuntimeFiles([string]$Runtime, [string]$OutputRoot, [string[]]$Names) {
    $plugins = Join-Path $OutputRoot 'BepInEx/plugins'
    foreach ($name in $Names) {
        $dest = Join-Path $plugins $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        [IO.File]::Copy((Join-Path $Runtime $name), $dest, $false)
    }
}
