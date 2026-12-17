$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$acadDir = "D:\Autodesk\AutoCAD 2024"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"

Write-Host "[1/2] Compiling CadDiffAcad2024.dll ..."
if ((Test-Path "$acadDir\AcCoreMgd.dll") -and (Test-Path "$acadDir\AcDbMgd.dll")) {
  & $csc /nologo /utf8output /target:library /platform:x64 /optimize+ `
    "/out:$src\CadDiffAcad2024.dll" `
    "/r:$acadDir\AcCoreMgd.dll" `
    "/r:$acadDir\AcDbMgd.dll" `
    "$src\Models.cs" `
    "$src\DiffEngine.cs" `
    "$src\CloudGeometry.cs" `
    "$src\SnapshotCodec.cs" `
    "$src\AcadPlugin.cs"
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} elseif (Test-Path "$src\CadDiffAcad2024.dll") {
  Write-Host "AutoCAD 2024 SDK DLLs not found locally; reusing prebuilt src\CadDiffAcad2024.dll."
} else {
  throw "Neither AutoCAD 2024 DLLs nor prebuilt src\CadDiffAcad2024.dll found."
}

Write-Host "[2/2] Compiling CAD图纸核对工具.exe ..."
$outExe = Join-Path $root "CAD图纸核对工具.exe"
& $csc /nologo /utf8output /target:winexe /platform:x64 /optimize+ `
  "/out:$outExe" `
  "/resource:$src\CadDiffAcad2024.dll,CadDiffTool.CadDiffAcad2024.dll" `
  /r:System.dll `
  /r:System.Drawing.dll `
  /r:System.Windows.Forms.dll `
  "$src\Models.cs" `
  "$src\DiffEngine.cs" `
  "$src\CloudGeometry.cs" `
  "$src\SnapshotCodec.cs" `
  "$src\DxfEngine.cs" `
  "$src\AcadRunner.cs" `
  "$src\MainForm.cs" `
  "$src\Program.cs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Build succeeded: $outExe"
