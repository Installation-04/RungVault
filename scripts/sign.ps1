# Authenticode-signs the given files with the certificate in $env:PFX (password in $env:CERT_PASSWORD).
# Used by the release workflow only when the signing secrets exist. Timestamped so signatures outlive the certificate.
param([Parameter(Mandatory)][string[]]$Files)
$ErrorActionPreference = 'Stop'
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw 'signtool.exe not found' }
foreach ($f in $Files) {
    & $signtool.FullName sign /f $env:PFX /p $env:CERT_PASSWORD /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $f
    if ($LASTEXITCODE -ne 0) { throw "Signing failed: $f" }
    & $signtool.FullName verify /pa $f
    if ($LASTEXITCODE -ne 0) { throw "Signature check failed: $f" }
}
