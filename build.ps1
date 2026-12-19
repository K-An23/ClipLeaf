param([switch]$Test, [string]$Destination = "$PSScriptRoot\bin")
$ErrorActionPreference = 'Stop'
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force $Destination | Out-Null
$refs = @("WindowsBase","PresentationCore","PresentationFramework","UIAutomationClient","UIAutomationTypes") | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$refs += @('/r:System.Xaml.dll','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
$sources = (Get-ChildItem "$PSScriptRoot\src\*.cs").FullName
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$Destination\ClipLeaf.exe" "/resource:$PSScriptRoot\src\Main.xaml,Main.xaml" @refs @sources
if ($LASTEXITCODE) { throw 'Build failed' }
if ($Test) {
    & "$fx\csc.exe" /nologo /target:exe /platform:x64 /codepage:65001 /main:Tests "/out:$Destination\Tests.exe" @refs @sources "$PSScriptRoot\tests\Tests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$Destination\Tests.exe"
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
