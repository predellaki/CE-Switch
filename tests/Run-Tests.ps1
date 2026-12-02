param([string]$CompilerPath = (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$inputs = Get-Content -LiteralPath (Join-Path $root 'build-inputs.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $CompilerPath -Algorithm SHA256).Hash -ne $inputs.CompilerSHA256) { throw 'Compiler fingerprint differs from the validated baseline.' }
$suites = @(
    @{ Name = 'Routing'; Sources = @('src\SearchRouting.cs', 'tests\RoutingTests.cs') },
    @{ Name = 'Preferences'; Sources = @('src\AppPreferences.cs', 'src\AppText.cs', 'tests\PreferencesTests.cs') },
    @{ Name = 'Installation'; Sources = @('src\Installation.cs', 'tests\InstallationTests.cs') },
    @{ Name = 'ConnectionSettings'; Sources = @('src\ConnectionSettings.cs', 'src\Installation.cs', 'src\AppPreferences.cs', 'src\AppText.cs', 'tests\ConnectionSettingsTests.cs') }
)
foreach ($suite in $suites) {
    $outputDirectory = Join-Path $root ('artifacts\tests\' + $suite.Name)
    [void][IO.Directory]::CreateDirectory($outputDirectory)
    $executable = Join-Path $outputDirectory ($suite.Name + 'Tests.exe')
    $sources = @($suite.Sources | ForEach-Object { Join-Path $root $_ })
    & $CompilerPath /nologo /target:exe /platform:x64 /optimize+ /utf8output /codepage:65001 /warnaserror+ /r:System.Xml.dll ('/out:' + $executable) $sources
    if ($LASTEXITCODE -ne 0) { throw ($suite.Name + ' compilation failed.') }
    Push-Location -LiteralPath $outputDirectory
    try {
        $arguments = @()
        if ($suite.Name -eq 'Preferences') { $arguments = @((Join-Path $root 'src\Installation.cs')) }
        $result = & $executable @arguments 2>&1
        $exitCode = $LASTEXITCODE
        $result | Set-Content -LiteralPath (Join-Path $outputDirectory 'results.txt') -Encoding UTF8
        $result | Select-Object -Last 1 | Write-Output
        if ($exitCode -ne 0) { throw ($suite.Name + ' tests failed. See artifacts/tests/' + $suite.Name + '/results.txt') }
    } finally {
        Pop-Location
    }
}
Write-Output 'PASS: all four isolated test suites.'
