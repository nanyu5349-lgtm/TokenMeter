& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /out:CodexMeter3.exe /r:System.Web.Extensions.dll Monitor.cs CodexFeed.cs
if ($LASTEXITCODE) { throw "Build failed" }
