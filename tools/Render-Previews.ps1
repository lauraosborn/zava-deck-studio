<#
.SYNOPSIS
    Renders slide previews (PNG) for PowerPoint files with PowerPoint, read-only.
.DESCRIPTION
    Zava Deck Studio - Built by Surface AI Factory.
    Opens each file read-only and without a window, exports every slide as PNG and closes it again.
    Nothing is saved back to the source file, so no sensitivity label is applied to it.
    Used for the template gallery thumbnails and for visual QA of generated decks.
.EXAMPLE
    .\tools\Render-Previews.ps1 -Path .\Templates -OutFolder .\Templates\Previews
#>
param(
    [Parameter(Mandatory)] [string]$Path,
    [string]$OutFolder,
    [int]$Width = 1600,
    [int]$Height = 900,
    [switch]$CoverOnly
)
$ErrorActionPreference = 'Stop'
$files = if (Test-Path $Path -PathType Container) { Get-ChildItem $Path -Filter *.pptx -File } else { Get-Item $Path }
if (-not $OutFolder) { $OutFolder = Join-Path (Split-Path ($files | Select-Object -First 1).FullName -Parent) 'Previews' }
New-Item -ItemType Directory -Force -Path $OutFolder | Out-Null
# PowerPoint resolves relative paths against its own working folder, so always pass absolute paths.
$OutFolder = (Resolve-Path $OutFolder).Path

$app = New-Object -ComObject PowerPoint.Application
$startedEmpty = $app.Presentations.Count -eq 0
try {
    foreach ($file in $files) {
        $stem = [IO.Path]::GetFileNameWithoutExtension($file.Name)
        # Open(FileName, ReadOnly, Untitled, WithWindow)
        $pres = $app.Presentations.Open($file.FullName, -1, 0, 0)
        try {
            $count = if ($CoverOnly) { 1 } else { $pres.Slides.Count }
            for ($i = 1; $i -le $count; $i++) {
                $target = Join-Path $OutFolder ('{0}-{1:00}.png' -f $stem, $i)
                $pres.Slides.Item($i).Export($target, 'PNG', $Width, $Height)
            }
            Copy-Item (Join-Path $OutFolder ('{0}-01.png' -f $stem)) (Join-Path $OutFolder "$stem.png") -Force
            Write-Host "Rendered $count slide(s) from $($file.Name)"
        }
        finally {
            $pres.Close()
            [void][Runtime.InteropServices.Marshal]::ReleaseComObject($pres)
        }
    }
}
finally {
    if ($startedEmpty -and $app.Presentations.Count -eq 0) { $app.Quit() }
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
}
