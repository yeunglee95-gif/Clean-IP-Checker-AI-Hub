$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
 $fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
 & "$fw\csc.exe" /nologo /langversion:5 /target:winexe /platform:x64 /optimize+ /win32icon:ai-hub.ico /win32manifest:app.manifest '/out:AI Hub.exe' /resource:Window.xaml,Window.xaml /resource:ai-hub.ico,ai-hub.ico "/lib:$fw\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll /r:System.Drawing.dll,System.Security.dll Hub.cs Gate.cs Targets.cs Editor.cs Imports.cs CatalogStore.cs Diagnostics.cs LocalChecks.cs Probe.cs Stability.cs DetailsView.cs Layout.cs SingleWindow.cs ExitsEditor.cs Cards.cs
 if($LASTEXITCODE){throw 'Compilation failed'}
}finally{Pop-Location}




