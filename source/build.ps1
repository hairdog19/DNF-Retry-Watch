$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
 $csc=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
 $utf=[Text.UTF8Encoding]::new($false)
 [IO.File]::WriteAllText("$PSScriptRoot\RetryWatch.lua",[IO.File]::ReadAllText("$PSScriptRoot\Detector.lua")+[Environment]::NewLine+[IO.File]::ReadAllText("$PSScriptRoot\Monitor.lua"),$utf)
 & $csc /nologo /target:winexe /platform:x64 /langversion:5 /codepage:65001 /optimize+ /win32icon:watch.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /resource:RetryWatch.lua,RetryWatch.lua /out:DNFRetryWatch.exe Engine.cs Deps.cs Scene.cs Panel.cs
 if($LASTEXITCODE -ne 0){throw "Compilation failed"}
 Get-FileHash .\DNFRetryWatch.exe
}finally{Pop-Location}
