param(
    [string]$CompilerPath = (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    [string]$StubPath
)
$ErrorActionPreference = 'Stop'
$inputs = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'build-inputs.json') -Raw | ConvertFrom-Json

function Assert-Hash([string]$Path, [string]$Expected, [string]$Label) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { throw ($Label + ' is missing: ' + $Path) }
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw ($Label + ' fingerprint differs from build-inputs.json: ' + $Path)
    }
}

Assert-Hash $CompilerPath $inputs.CompilerSHA256 'Compiler'
if (!$StubPath) {
    $edgeRoot = Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application'
    if (Test-Path -LiteralPath $edgeRoot -PathType Container) {
        foreach ($version in Get-ChildItem -LiteralPath $edgeRoot -Directory | Sort-Object Name) {
            $candidate = Join-Path $version.FullName 'BHO\ie_to_edge_stub.exe'
            if ((Test-Path -LiteralPath $candidate -PathType Leaf) -and
                (Get-FileHash -LiteralPath $candidate -Algorithm SHA256).Hash -eq $inputs.StubSHA256) {
                $StubPath = $candidate
                break
            }
        }
    }
    if (!$StubPath) { throw 'Pinned Edge helper not found. Supply -StubPath for the exact helper described in README.md.' }
}
Assert-Hash $StubPath $inputs.StubSHA256 'Microsoft helper'
if ((Get-AuthenticodeSignature -LiteralPath $StubPath).Status -ne 'Valid') { throw 'Microsoft helper signature is not valid.' }
$icon = Join-Path $PSScriptRoot 'assets\chrome-edge.ico'
Assert-Hash $icon $inputs.IconSHA256 'Approved icon'

$outputDirectory = Join-Path $PSScriptRoot 'artifacts'
[void][IO.Directory]::CreateDirectory($outputDirectory)
$output = Join-Path $outputDirectory 'CE-Switch.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name)
& $CompilerPath /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /warnaserror+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Core.dll ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')) ('/win32icon:' + $icon) ('/resource:' + $StubPath + ',EdgeStub') ('/out:' + $output) $sources.FullName
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$fingerprint = [ordered]@{
    Version = $inputs.Version
    CompilerSHA256 = $inputs.CompilerSHA256
    StubSHA256 = $inputs.StubSHA256
    IconSHA256 = $inputs.IconSHA256
    OutputSHA256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
    OutputBytes = (Get-Item -LiteralPath $output).Length
    Sources = @($sources | ForEach-Object { [ordered]@{ Path = 'src/' + $_.Name; SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } })
}
$fingerprint | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $outputDirectory 'build-fingerprint.json') -Encoding UTF8
[pscustomobject]$fingerprint | Select-Object Version,OutputSHA256,OutputBytes
