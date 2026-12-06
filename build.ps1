# Builds "Badge Uploader.exe". The receiver's address comes from address.txt.
param([string]$Out = "Badge Uploader.exe")
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$address = (Get-Content (Join-Path $here "address.txt") -Raw).Trim()
if ($address -notmatch '^https://[a-z0-9.-]+$') { throw "address.txt doesn't hold an https address" }
$src = Join-Path $env:TEMP ("badge-uploader-" + [guid]::NewGuid().ToString("N") + ".cs")
[IO.File]::WriteAllText($src, [IO.File]::ReadAllText((Join-Path $here "Uploader.cs")).Replace("@ADDRESS@", $address))
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /warnaserror+ "/out:$(Join-Path $here $Out)" "/win32icon:$(Join-Path $here 'badge.ico')" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll $src
$code = $LASTEXITCODE
Remove-Item $src
if ($code) { throw "the compiler said no" }
"built: $(Join-Path $here $Out)"