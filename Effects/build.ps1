# Compiles MapColors.fx to the fx_2_0 bytecode FNA loads, with the newest Windows SDK fxc. The .fxb is committed:
# only needed after editing the .fx.
$fxc = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\fxc.exe" | Sort-Object FullName | Select-Object -Last 1
if (-not $fxc) { throw "fxc.exe not found: install the Windows 10/11 SDK" }
& $fxc /nologo /T fx_2_0 /O3 /Fo "$PSScriptRoot\MapColors.fxb" "$PSScriptRoot\MapColors.fx"
exit $LASTEXITCODE
