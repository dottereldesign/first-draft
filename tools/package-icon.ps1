param([string]$Source = (Join-Path $PSScriptRoot '..\src\windows\assets\FirstDraft.png'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$taskProject = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\windows'
$taskSourceImage = [System.Drawing.Bitmap]::new([System.IO.Path]::GetFullPath($Source))
try {
    if ($taskSourceImage.Width -ne $taskSourceImage.Height) { throw 'The icon master must be square.' }
    foreach ($taskPoint in @(@(0,0), @(($taskSourceImage.Width - 1),0), @(0,($taskSourceImage.Height - 1)), @(($taskSourceImage.Width - 1),($taskSourceImage.Height - 1)))) {
        if ($taskSourceImage.GetPixel($taskPoint[0],$taskPoint[1]).A -ne 0) { throw 'The icon corners must have real transparency before packaging.' }
    }
    $taskFrames = @()
    foreach ($taskSize in @(16,20,24,28,32,40,48,64,128,256)) {
        $taskBitmap = [System.Drawing.Bitmap]::new($taskSize,$taskSize,[System.Drawing.Imaging.PixelFormat]::Format32bppPArgb)
        $taskGraphics = [System.Drawing.Graphics]::FromImage($taskBitmap)
        $taskAttributes = [System.Drawing.Imaging.ImageAttributes]::new()
        $taskStream = [System.IO.MemoryStream]::new()
        try {
            $taskGraphics.Clear([System.Drawing.Color]::Transparent)
            $taskGraphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $taskGraphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $taskGraphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $taskGraphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $taskAttributes.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
            $taskGraphics.DrawImage($taskSourceImage,[System.Drawing.Rectangle]::new(0,0,$taskSize,$taskSize),0,0,$taskSourceImage.Width,$taskSourceImage.Height,[System.Drawing.GraphicsUnit]::Pixel,$taskAttributes)
            $taskBitmap.Save($taskStream,[System.Drawing.Imaging.ImageFormat]::Png)
            $taskBytes = $taskStream.ToArray()
            $taskFrames += [pscustomobject]@{ Size=$taskSize; Bytes=$taskBytes }
            if ($taskSize -eq 64) { [System.IO.File]::WriteAllBytes((Join-Path $taskProject 'ui\icon.png'),$taskBytes) }
        }
        finally { $taskStream.Dispose();$taskAttributes.Dispose();$taskGraphics.Dispose();$taskBitmap.Dispose() }
    }
    $taskIconStream = [System.IO.File]::Create((Join-Path $taskProject 'assets\FirstDraft.ico'))
    $taskWriter = [System.IO.BinaryWriter]::new($taskIconStream)
    try {
        $taskWriter.Write([uint16]0);$taskWriter.Write([uint16]1);$taskWriter.Write([uint16]$taskFrames.Count)
        $taskOffset = 6 + 16 * $taskFrames.Count
        foreach ($taskFrame in $taskFrames) {
            $taskDimension = if ($taskFrame.Size -eq 256) { 0 } else { $taskFrame.Size }
            $taskWriter.Write([byte]$taskDimension);$taskWriter.Write([byte]$taskDimension)
            $taskWriter.Write([byte]0);$taskWriter.Write([byte]0)
            $taskWriter.Write([uint16]1);$taskWriter.Write([uint16]32)
            $taskWriter.Write([uint32]$taskFrame.Bytes.Length);$taskWriter.Write([uint32]$taskOffset)
            $taskOffset += $taskFrame.Bytes.Length
        }
        foreach ($taskFrame in $taskFrames) { $taskWriter.Write([byte[]]$taskFrame.Bytes) }
    }
    finally { $taskWriter.Dispose();$taskIconStream.Dispose() }
    Write-Output "Packaged $($taskFrames.Count) transparent Windows icon sizes and the header PNG."
}
finally { $taskSourceImage.Dispose() }
