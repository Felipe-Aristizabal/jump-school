# One-time Python setup (Windows): uv + Python 3.10.12 venv at Training/.venv with the pinned trainer.
#   powershell -ExecutionPolicy Bypass -File Training/scripts/setup.ps1
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..\..')

$uv = (Get-Command uv -ErrorAction SilentlyContinue).Source
if (-not $uv) {
    winget install --id astral-sh.uv -e --accept-source-agreements --accept-package-agreements
    # winget's PATH alias only shows up in new shells; find the binary directly for this one.
    $uv = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" -Recurse -Filter uv.exe | Select-Object -First 1 -ExpandProperty FullName
}

& $uv python install 3.10.12   # may print a harmless "minor version link" error on Windows
& $uv venv Training/.venv --python 3.10.12
& $uv pip install --python Training/.venv -r Training/requirements.txt
& Training/.venv/Scripts/python -m mlagents.trainers.learn --help | Select-Object -First 1
