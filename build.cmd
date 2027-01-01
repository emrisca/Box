@echo off
rem Builds Box.exe with the C# compiler that ships with Windows. Nothing to install.
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%NET%\csc.exe" /nologo /target:winexe /out:"%~dp0Box.exe" /win32icon:"%~dp0box.ico" /lib:"%NET%\WPF" ^
 /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll ^
 /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll "%~dp0Box.cs" "%~dp0Desktop.cs" "%~dp0Sound.cs" "%~dp0Account.cs" "%~dp0Extras.cs" "%~dp0Agent.cs" "%~dp0Quiet.cs" "%~dp0Eyes.cs" "%~dp0AgentDesk.cs" "%~dp0AgentLook.cs" "%~dp0AgentExtras.cs" "%~dp0Recorder.cs" "%~dp0Pointer.cs" "%~dp0PointerGuard.cs" "%~dp0AgentArrange.cs" "%~dp0BarUi.cs" "%~dp0MiniPlayer.cs" "%~dp0AgentFind.cs" "%~dp0AgentDeliver.cs" "%~dp0AgentTools.cs" "%~dp0Theme.cs" "%~dp0Version.cs" /resource:"%~dp0assets\sunflower.txt",sunflower.txt /resource:"%~dp0assets\tartan.txt",tartan.txt /resource:"%~dp0assets\grove.txt",grove.txt /resource:"%~dp0assets\done.wav",done.wav
