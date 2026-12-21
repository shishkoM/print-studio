# Runs only on the temporary GitHub Windows image after the PSA queue exists.
# Exercise normal GDI printing with no filename and no PrintToFile.
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted Windows VM.'
}
$package=Get-AppxPackage -Name 'Local.PrintStudio5.Preview' -ErrorAction Stop
if (!$package -or !$package.PackageFamilyName) { throw 'Missing package on test user.' }
$target=Get-Printer -Name 'Print Studio 5' -ErrorAction Stop
if (!$target.PortName.StartsWith($package.PackageFamilyName + '_',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'The queue belongs to a different package.'
}
$folder=Join-Path $env:LOCALAPPDATA ("Packages\"+$package.PackageFamilyName+"\LocalState\Inbox")
function Get-CompletedJobs {
    if(Test-Path -LiteralPath $folder){
        Get-ChildItem -LiteralPath $folder -File -Filter 'job-*.pdf'
    }
}
$old=@(Get-CompletedJobs | Select-Object -ExpandProperty Name)
$start=Get-Date
$senderJob=Start-Job -ScriptBlock {
    $ErrorActionPreference='Stop'
    Add-Type -AssemblyName System.Drawing
    for($i=1;$i -le 2;$i++) {
        $doc=New-Object System.Drawing.Printing.PrintDocument
        try {
            $doc.PrinterSettings.PrinterName='Print Studio 5'
            if(!$doc.PrinterSettings.IsValid) { throw 'Queue not visible to PrintDocument.' }
            $doc.DocumentName="Automatic queue check $i"
            $doc.PrintController=New-Object System.Drawing.Printing.StandardPrintController
            $doc.add_PrintPage({
                param($from,$page)
                $page.Graphics.DrawString($from.DocumentName,[System.Drawing.SystemFonts]::DefaultFont,[System.Drawing.Brushes]::Black,48,46)
            })
            $doc.Print()
            Write-Output "Submitted $i"
        } finally { $doc.Dispose() }
    }
}
try {
    if(!(Wait-Job -Job $senderJob -Timeout 50)) { throw 'Virtual printing timed out.' }
    Receive-Job $senderJob -ErrorAction Stop
    $limit=(Get-Date).AddSeconds(40)
    do {
        $incoming=@(Get-CompletedJobs | Where-Object {$old -notcontains $_.Name})
        if($incoming.Count -ge 2){ break }
        Start-Sleep -Milliseconds 600
    } while ((Get-Date) -lt $limit)
    if($incoming.Count -ne 2){throw "Expected two separate automatic jobs, found $($incoming.Count)."}
    foreach ($file in $incoming) {
        $bytes=[IO.File]::ReadAllBytes($file.FullName)
        $pdf=[Text.Encoding]::ASCII.GetString($bytes)
        if (!$pdf.StartsWith('%PDF-') -or !$pdf.Contains('%%EOF')) {throw 'Invalid output PDF.'}
        Write-Host "PASS - $($file.Name) - $($bytes.Length) bytes"
    }
} catch {
    $failure=$_
    Get-PrintJob -PrinterName 'Print Studio 5' -ErrorAction SilentlyContinue | Select-Object Id,JobStatus,Size | Format-Table -AutoSize
    foreach($log in @('Microsoft-Windows-PrintService/Admin','Microsoft-Windows-AppModel-Runtime/Admin','Application')) {
        Get-WinEvent -FilterHashtable @{LogName=$log;StartTime=$start} -MaxEvents 20 -ErrorAction SilentlyContinue |
          Where-Object {$_.Message -match 'PrintStudio|Print Studio|PrintWorkflow|backgroundTaskHost|Print Support'} |
          Select-Object Id,Message | Format-List
    }
    throw $failure
} finally {
    Remove-Job $senderJob -Force -ErrorAction SilentlyContinue
}
