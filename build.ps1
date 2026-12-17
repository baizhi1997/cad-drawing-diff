param(
  [switch]$ForceNuGetSdk
)

$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$acadDir = "D:\Autodesk\AutoCAD 2024"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"

function Get-NuGetAcadSdk {
  $sdkDir = Join-Path $env:TEMP "acad_sdk_24_3"
  $acCore = Join-Path $sdkDir "AcCoreMgd.dll"
  $acDb = Join-Path $sdkDir "AcDbMgd.dll"
  if ((Test-Path $acCore) -and (Test-Path $acDb)) {
    return $sdkDir
  }

  New-Item -ItemType Directory -Force -Path $sdkDir | Out-Null
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

  $packages = @(
    @{ Name = "autocad.net.core"; Version = "24.3.0"; Entry = "lib/net47/AcCoreMgd.dll"; OutFile = $acCore },
    @{ Name = "autocad.net.model"; Version = "24.3.0"; Entry = "lib/net47/AcDbMgd.dll"; OutFile = $acDb }
  )

  foreach ($pkg in $packages) {
    $nupkgPath = Join-Path $sdkDir "$($pkg.Name).$($pkg.Version).nupkg"
    $url = "https://api.nuget.org/v3-flatcontainer/$($pkg.Name)/$($pkg.Version)/$($pkg.Name).$($pkg.Version).nupkg"
    Write-Host "Downloading $($pkg.Name) $($pkg.Version) from NuGet..."
    Invoke-WebRequest -Uri $url -OutFile $nupkgPath -UseBasicParsing
    $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkgPath)
    try {
      $entry = $zip.GetEntry($pkg.Entry)
      if (-not $entry) { throw "Entry $($pkg.Entry) not found in $nupkgPath" }
      [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $pkg.OutFile, $true)
    } finally {
      $zip.Dispose()
    }
  }
  return $sdkDir
}

Write-Host "[1/2] Compiling CadDiffAcad2024.dll ..."
$refDir = $null
if (-not $ForceNuGetSdk -and (Test-Path "$acadDir\AcCoreMgd.dll") -and (Test-Path "$acadDir\AcDbMgd.dll")) {
  $refDir = $acadDir
} elseif ($ForceNuGetSdk -or -not (Test-Path "$src\CadDiffAcad2024.dll")) {
  $refDir = Get-NuGetAcadSdk
}

if ($refDir) {
  & $csc /nologo /utf8output /target:library /platform:x64 /optimize+ `
    "/out:$src\CadDiffAcad2024.dll" `
    "/r:$refDir\AcCoreMgd.dll" `
    "/r:$refDir\AcDbMgd.dll" `
    "$src\Models.cs" `
    "$src\DiffEngine.cs" `
    "$src\CloudGeometry.cs" `
    "$src\SnapshotCodec.cs" `
    "$src\AcadPlugin.cs"
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
  Write-Host "AutoCAD 2024 SDK DLLs not found locally; reusing prebuilt src\CadDiffAcad2024.dll."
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
