param(
    [ValidateSet("Dev", "Release")]
    [string]$Mode = "Release",
    [string]$SteamAppId = "480",
    [switch]$SkipGodotExport
)

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$GodotCandidates = @(
    "E:\Download\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
)
$GodotExe = $GodotCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $GodotExe) { throw "Godot 4.7.2 Mono console executable not found." }
$TemplatesDir = Join-Path $env:APPDATA "Godot\export_templates\4.7.2.stable.mono"

$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"

function Invoke-GodotHeadlessExport {
    param([string]$PresetName, [string]$OutputExe)

    $proc = Start-Process -FilePath $GodotExe `
        -ArgumentList "--headless --path `"$ProjectRoot`" --export-release `"$PresetName`" `"$OutputExe`"" `
        -NoNewWindow -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    $stableTicks = 0
    $lastLen = -1L

    while (-not $proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 500
        if (Test-Path $OutputExe) {
            $len = (Get-Item $OutputExe).Length
            if ($len -ge 10MB -and $len -eq $lastLen) {
                $unlocked = $false
                try {
                    $fs = [System.IO.File]::Open($OutputExe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
                    $fs.Close()
                    $unlocked = $true
                } catch { }
                if ($unlocked) {
                    $stableTicks++
                    if ($stableTicks -ge 6) {
                        if (-not $proc.HasExited) {
                            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                        }
                        break
                    }
                }
            } else {
                $stableTicks = 0
                $lastLen = $len
            }
        }
    }

    if (-not $proc.HasExited) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    }
    if (-not (Test-Path $OutputExe) -or ((Get-Item $OutputExe).Length -lt 10MB)) {
        throw "Godot export failed for preset '$PresetName' (exit=$($proc.ExitCode))"
    }
}

Push-Location $ProjectRoot
try {
    if ($Mode -eq "Dev") {
        $OutDir = Join-Path $ProjectRoot "build\windows"
        Write-Host "[DEV 1/3] Compiling AetherCrown (Release)..."
        dotnet build .\AetherCrown.csproj -c Release
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }

        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
        $DestGameData = Join-Path $OutDir "game_data"
        $SrcGameData = Join-Path $ProjectRoot "game_data"
        if (Test-Path $SrcGameData) {
            robocopy $SrcGameData $DestGameData /MIR /NFL /NDL /NJH /NJS /NC /NS /NP | Out-Null
            if ($LASTEXITCODE -gt 7) { throw "robocopy failed ($LASTEXITCODE)" }
        }

        if ($SkipGodotExport) {
            Write-Host "[DEV 3/3] Skipped Godot export (-SkipGodotExport)."
            exit 0
        }

        if (-not (Test-Path $TemplatesDir)) {
            Write-Warning "Godot 4.7.2.stable.mono export templates not found at: $TemplatesDir"
            exit 2
        }

        $ExeOut = Join-Path $OutDir "AetherCrown.exe"
        Invoke-GodotHeadlessExport -PresetName "Windows Desktop" -OutputExe $ExeOut
        Write-Host "[DEV COMPLETE] $ExeOut"
        exit 0
    }

    # --- Release / Steam-ready distribution build (zero loose assets, zero .cs source, zero .pdb symbols) ---
    $DistDir = Join-Path $ProjectRoot "build\dist"
    if (Test-Path $DistDir) {
        Remove-Item -Recurse -Force $DistDir
    }
    New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

    Write-Host "[DIST 1/4] Compiling AetherCrown (Release, stripped symbols)..."
    dotnet build .\AetherCrown.csproj -c Release -p:DebugType=none -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

    Write-Host "[DIST 2/4] Encrypting & compressing game_data -> build\dist\game_data.acpack..."
    $SrcGameData = Join-Path $ProjectRoot "game_data"
    $PackOut = Join-Path $DistDir "game_data.acpack"
    dotnet run --project .\tools\AcPackTool\AcPackTool.csproj -c Release -- $SrcGameData $PackOut
    if ($LASTEXITCODE -ne 0) { throw "AcPackTool failed ($LASTEXITCODE)" }

    Write-Host "[DIST 3/4] Writing Steam distribution metadata (steam_appid.txt)..."
    Set-Content -Path (Join-Path $DistDir "steam_appid.txt") -Value $SteamAppId -NoNewline -Encoding ASCII

    # Guardrail audit: verify zero .cs or .pdb files exist in build/dist
    $Leaked = Get-ChildItem -Recurse $DistDir -File | Where-Object { $_.Extension -in @('.cs', '.pdb', '.tmx', '.ini') }
    if ($Leaked) {
        throw "Source/loose files leaked into dist: $($Leaked.FullName -join ', ')"
    }

    if ($SkipGodotExport) {
        Write-Host "[DIST 4/4] Staging complete (zero source/loose files). Export skipped (-SkipGodotExport)."
        exit 0
    }

    if (-not (Test-Path $TemplatesDir)) {
        Write-Warning "Godot 4.7.2.stable.mono export templates missing at: $TemplatesDir"
        Write-Host "Install Godot_v4.7.2-stable_mono_export_templates.tpz via Godot Editor -> Manage Export Templates, then run:"
        Write-Host "  powershell -ExecutionPolicy Bypass -File .\tools\build_exe.ps1 -Mode Release"
        exit 2
    }

    Write-Host "[DIST 4/4] Exporting encrypted Steam Release .exe (embedded .pck, no console, no debug symbols)..."
    $ExeOut = Join-Path $DistDir "AetherCrown.exe"
    Invoke-GodotHeadlessExport -PresetName "Windows Desktop (Steam Release)" -OutputExe $ExeOut

    # Final cleanup of any pdb produced alongside .exe if Godot copied one
    Get-ChildItem -Recurse $DistDir -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue
    # Pre-create top-level saves/ folder alongside game_data.acpack so zipped/renamed bundles have it ready
    New-Item -ItemType Directory -Force -Path (Join-Path $DistDir "saves") | Out-Null
    Write-Host "[DIST COMPLETE] Ready to zip or upload to Steamworks Depot: $DistDir"
}
finally {
    Pop-Location
}
