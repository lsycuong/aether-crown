# Shared AetherMasterPalette Quantization helper for all slice_*.ps1 scripts (SYS_10 §4.3)
function Invoke-AetherPaletteQuantize {
    param(
        [Parameter(Mandatory = $true)][string[]]$Paths,
        [ValidateSet("sprite", "terrain", "ui")][string]$Mode = "sprite",
        [int]$AlphaThresh = 128
    )

    $PyExe = Join-Path $PSScriptRoot "..\open_source\.venv\Scripts\python.exe"
    $PyScript = Join-Path $PSScriptRoot "palette_quantizer.py"
    if (-not (Test-Path $PyExe)) {
        throw "Open-source Python venv missing at $PyExe. Run setup first."
    }
    if (-not (Test-Path $PyScript)) {
        throw "palette_quantizer.py missing at $PyScript."
    }

    & $PyExe $PyScript --mode $Mode --alpha-thresh $AlphaThresh @Paths
    if ($LASTEXITCODE -ne 0) {
        throw "palette_quantizer.py failed ($LASTEXITCODE)"
    }
}
