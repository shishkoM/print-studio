$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-StudioTest {
    param([string]$Mode)
    & .\out\TestWindows.exe $Mode
    if ($LASTEXITCODE -ne 0) { throw "Windows check failed ($Mode)." }
}
function Write-TestSummary([string]$Line) {
    Write-Host $Line
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value "- $Line" -Encoding utf8 }
}
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Run queue creation and the unsigned package probe only on a disposable GitHub-hosted Windows VM.'
}
Write-TestSummary ([Environment]::OSVersion.VersionString)
Invoke-StudioTest 'wizard'
Write-TestSummary 'PASS - setup window, integrity and extraction'
$tool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" |
    Where-Object { [version]$_.Directory.Parent.Name -ge [version]'10.0.26100.0' } |
    Sort-Object FullName -Descending | Select-Object -First 1
if (!$tool) { throw 'The runner needs Windows SDK 26100 or newer.' }
& $tool.FullName unpack /p out\PrintStudio5.msix /d out\unpacked /o
if ($LASTEXITCODE -ne 0) {throw 'MakeAppx unpack failed'}
& $tool.FullName pack /d out\unpacked /p out\repacked.msix /o
if ($LASTEXITCODE -ne 0) {throw 'MakeAppx validation failed'}
Write-TestSummary 'PASS - Windows SDK unpack and repack'
$spooler = Get-Service Spooler -ErrorAction SilentlyContinue
if ($spooler -and $spooler.Status -ne 'Running') {
    try { Start-Service Spooler } catch { Write-Warning $_.Exception.Message }
}
$driver = Get-PrinterDriver -Name 'Microsoft Print To PDF' -ErrorAction SilentlyContinue
if (!$driver) {
    try {Add-PrinterDriver -Name 'Microsoft Print To PDF'} catch {Write-Warning $_.Exception.Message}
    $driver = Get-PrinterDriver -Name 'Microsoft Print To PDF' -ErrorAction SilentlyContinue
}
if ($driver -and (Get-PrinterPort -Name 'PORTPROMPT:' -ErrorAction SilentlyContinue)) {
    Invoke-StudioTest 'printer'
    $q = Get-Printer -Name 'Print Studio 5 (PDF)'
    if ($q.DriverName -ne 'Microsoft Print To PDF' -or $q.PortName -ne 'PORTPROMPT:') {throw 'Wrong queue configuration'}
    Write-TestSummary 'PASS - registry of PDF queue confirmed via Get-Printer'
    Add-Type -AssemblyName System.Drawing
    $doc = New-Object System.Drawing.Printing.PrintDocument
    try {
        $doc.PrinterSettings.PrinterName=$q.Name
        $doc.PrinterSettings.PrintToFile=$true
        $path=Join-Path $PWD 'out\queue-test.pdf'
        $doc.PrinterSettings.PrintFileName=$path
        $doc.PrintController=New-Object System.Drawing.Printing.StandardPrintController
        $doc.add_PrintPage({param($sender,$page) $page.Graphics.DrawString('Print Studio 5.7.0',[System.Drawing.SystemFonts]::DefaultFont,[System.Drawing.Brushes]::Black,40,40)})
        $doc.Print()
        for ($i=0;$i -lt 40 -and !(Test-Path $path);$i++) { Start-Sleep -Milliseconds 500 }
        Start-Sleep -Seconds 2
        if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($path),0,5) -ne '%PDF-') { throw 'PDF rendering failed' }
        Write-TestSummary 'PASS - real test page through the PDF queue'
    } finally { $doc.Dispose() }
    # Exercise the editor's own output path against an isolated file port.
    $outputPath = Join-Path $env:RUNNER_TEMP 'studio-picker-result.pdf'
    $name = 'Studio Output Test'
    Add-PrinterPort -Name $outputPath
    try {
        Add-Printer -Name $name -DriverName $driver.Name -PortName $outputPath
        try {
            Copy-Item .\out\Portable\*.dll .\out\
            python -m pip install --quiet playwright==1.56.0 pymupdf==1.26.6
            if ($LASTEXITCODE -ne 0) { throw 'Browser test tools missing.' }
            python tests/browser.py
            if ($LASTEXITCODE -ne 0) { throw 'Desktop browser fallback failed.' }
            Write-TestSummary 'PASS - desktop without WebView2, offline Edge and Chrome, queue, PDF output and preferences'
            & .\out\TestOutput.exe
            if ($LASTEXITCODE -ne 0) { throw 'Application output test failed.' }
            for ($i=0; $i -lt 50; $i++) {
                if ((Test-Path $outputPath) -and (Get-Item $outputPath).Length -gt 100) { break }
                Start-Sleep -Milliseconds 400
            }
            Start-Sleep -Seconds 2
            $content = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($outputPath))
            if (!$content.StartsWith('%PDF-') -or !$content.Contains('%%EOF')) { throw 'Incomplete picker output.' }
            Write-TestSummary 'PASS - Studio picker destination, rejected input queues, unchanged Windows default and actual PDF output'
        } finally { Remove-Printer -Name $name }
    } finally {
        # Some hosted images reject backslashes in a file port during
        # removal. Only an unused port on this disposable VM may remain.
        try {
            Remove-PrinterPort -Name $outputPath -ErrorAction Stop
        } catch {
            if ($_.FullyQualifiedErrorId -notmatch '0x80070709') { throw }
            if (Get-Printer | Where-Object { $_.PortName -eq $outputPath }) { throw }
            Write-Warning 'The file port is unused. The hosted VM teardown will discard it (0x80070709).'
        }
    }
} else {
    Write-TestSummary 'SKIPPED - server image lacks the Microsoft Print To PDF driver or PORTPROMPT port'
    Write-Warning 'Virtual printer creation was not verified.'
}
try {
    Invoke-StudioTest 'auto'
    for ($i=0;$i -lt 25 -and !(Get-Printer -Name 'Print Studio 5' -ErrorAction SilentlyContinue);$i++){Start-Sleep -Seconds 1}
    if (!(Get-Printer -Name 'Print Studio 5' -ErrorAction SilentlyContinue)) {throw 'Registration did not produce a virtual printer'}
    $found=Get-Printer -Name 'Print Studio 5' -ErrorAction Stop
    Write-TestSummary "PASS - automatic queue registered ($($found.DriverName), $($found.PortName))"
} catch {
    Write-TestSummary 'Automatic mode was not verified. See deployment events in the job log.'
    Write-Host $_.Exception.Message
    Get-Printer -ErrorAction SilentlyContinue | Select-Object Name,DriverName,PortName | Format-Table -AutoSize
    Get-AppxPackage -Name 'Local.PrintStudio5.Preview' -ErrorAction SilentlyContinue | Select-Object Name,Version,Status | Format-List
    Get-WinEvent -LogName 'Microsoft-Windows-PrintService/Admin' -MaxEvents 15 -ErrorAction SilentlyContinue | Select-Object Id,Message | Format-List
    Get-WinEvent -LogName 'Microsoft-Windows-AppXDeploymentServer/Operational' -MaxEvents 50 -ErrorAction SilentlyContinue |
       Where-Object Message -Match 'PrintStudio|printSupportVirtualPrinterWorkflow' | Select-Object -First 10 Id,Message | Format-List
    if ((Get-CimInstance Win32_OperatingSystem).ProductType -eq 1) {throw}
    Write-Warning 'Server is not Windows 11. Do not count this as a successful desktop registration.'
    exit 0
}

& (Join-Path $PSScriptRoot 'VirtualJobs.ps1')
Write-TestSummary 'PASS - two separate complete PDFs received through the automatic queue'
