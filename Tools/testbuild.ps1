# Runs EditMode tests and/or builds the Windows demo in batchmode.
# Usage: powershell -File Tools/testbuild.ps1 [-SkipTests] [-SkipBuild]
param([switch]$SkipTests, [switch]$SkipBuild)
$u = "C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe"
$proj = Split-Path $PSScriptRoot -Parent
$out = $PSScriptRoot
Get-Process ProperTime -ErrorAction SilentlyContinue | Stop-Process
if (-not $SkipTests) {
    Remove-Item (Join-Path $out "results.xml") -ErrorAction SilentlyContinue
    $results = Join-Path $out "results.xml"
    $testLog = Join-Path $out "test.log"
    Start-Process -FilePath $u -ArgumentList @("-batchmode", "-projectPath", "`"$proj`"", "-runTests", "-testPlatform", "EditMode", "-assemblyNames", "ProperTime.Tests.EditMode", "-testResults", "`"$results`"", "-logFile", "`"$testLog`"") -Wait | Out-Null
    Select-String -Path $testLog -Pattern "error CS|Shader error" | Select-Object -First 20 | ForEach-Object { $_.Line }
    if (Test-Path $results) {
        [xml]$x = Get-Content $results; $r = $x.'test-run'
        "TESTS total=$($r.total) passed=$($r.passed) failed=$($r.failed)"
        $x.SelectNodes("//test-case[@result!='Passed']") | ForEach-Object { "FAIL $($_.name): $($_.failure.message.InnerText)" }
        $x.SelectNodes("//test-case/output") | ForEach-Object { "  > " + $_.InnerText.Trim() }
    } else { "NO TEST RESULTS (compile error?)"; exit 1 }
}
if (-not $SkipBuild) {
    $buildLog = Join-Path $out "build.log"
    Start-Process -FilePath $u -ArgumentList @("-batchmode", "-quit", "-projectPath", "`"$proj`"", "-executeMethod", "ProperTime.Editor.ProjectSetup.BuildWindowsDemo", "-logFile", "`"$buildLog`"") -Wait | Out-Null
    Select-String -Path $buildLog -Pattern "error CS|Shader error|\[ProperTime\] Build" | Select-Object -First 20 | ForEach-Object { $_.Line }
}
