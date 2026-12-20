# Run once after cloning. Does not install into the system Python.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$python = '.\.bm-runtime\Scripts\python.exe'
if (!(Test-Path -LiteralPath $python)) {
    if (Get-Command py.exe -ErrorAction SilentlyContinue) {
        py.exe -3.12 -m venv .bm-runtime
    } else {
        python.exe -m venv .bm-runtime
    }
    if ($LASTEXITCODE) { throw 'Install Python 3.12 and retry.' }
}
& $python -m pip install --disable-pip-version-check 'basic-memory==1.1.0'
if ($LASTEXITCODE -or !(Test-Path -LiteralPath '.\.bm-runtime\Scripts\bm.exe')) {
    throw 'Basic Memory installation failed.'
}
