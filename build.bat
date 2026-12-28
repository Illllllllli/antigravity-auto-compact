@echo off
setlocal
cd /d "%~dp0"

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] .NET Framework csc.exe not found at %CSC%
    exit /b 1
)

echo [1/3] Generating app.ico ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-Type -AssemblyName System.Drawing; $bmp=New-Object System.Drawing.Bitmap 64,64; $g=[System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode='AntiAlias'; $g.TextRenderingHint='AntiAliasGridFit'; $g.Clear([System.Drawing.Color]::Transparent); $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(166,227,161))),4,4,56,56); $sf=New-Object System.Drawing.StringFormat; $sf.Alignment='Center'; $sf.LineAlignment='Center'; $g.DrawString('C',(New-Object System.Drawing.Font('Segoe UI',28,[System.Drawing.FontStyle]::Bold,[System.Drawing.GraphicsUnit]::Pixel)),(New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(17,17,27))),(New-Object System.Drawing.RectangleF(0,2,64,62)),$sf); $g.Dispose(); $ms=New-Object System.IO.MemoryStream; $bmp.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png); $png=$ms.ToArray(); $fs=[System.IO.File]::Create('app.ico'); $bw=New-Object System.IO.BinaryWriter($fs); $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1); $bw.Write([byte]64); $bw.Write([byte]64); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$png.Length); $bw.Write([uint32]22); $bw.Write($png); $bw.Close(); $fs.Close()"
if errorlevel 1 (
    echo [ERROR] Failed to generate app.ico
    exit /b 1
)

echo [2/3] Compiling AntigravityAutoCompact.exe ...
"%CSC%" /nologo /utf8output /target:winexe /optimize+ /win32icon:app.ico /out:AntigravityAutoCompact.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll TrayApp.cs
if errorlevel 1 (
    echo [ERROR] Build failed for AntigravityAutoCompact.exe.
    exit /b 1
)

echo [3/3] Compiling UiaHelper.exe ...
"%CSC%" /nologo /utf8output /target:exe /optimize+ /out:UiaHelper.exe /lib:"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Windows.Forms.dll UiaHelper.cs
if errorlevel 1 (
    echo [ERROR] Build failed for UiaHelper.exe.
    exit /b 1
)

echo [OK] Built AntigravityAutoCompact.exe and UiaHelper.exe successfully!
endlocal
