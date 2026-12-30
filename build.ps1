# Builds TurntableReceiver.exe with the compiler that ships with Windows.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
if (!(Test-Path "$PSScriptRoot\app.ico")) { & "$PSScriptRoot\make-icon.ps1" }
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ `
  "/out:$PSScriptRoot\TurntableReceiver.exe" "/win32icon:$PSScriptRoot\app.ico" `
  "/resource:$PSScriptRoot\app.ico,app.ico" "/resource:$PSScriptRoot\MainWindow.xaml,MainWindow.xaml" `
  "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll" `
  "/r:$fw\System.Threading.Tasks.dll" "/r:$fw\System.Runtime.WindowsRuntime.dll" "/r:$fw\System.Xaml.dll" "/r:$fw\System.Windows.Forms.dll" "/r:$fw\System.Drawing.dll" `
  "/r:$fw\WPF\WindowsBase.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\PresentationFramework.dll" `
  "/r:$md\Windows.Foundation.winmd" "/r:$md\Windows.Devices.winmd" "/r:$md\Windows.Media.winmd" `
  "$PSScriptRoot\TurntableReceiver.cs" "$PSScriptRoot\MainWindow.cs" "$PSScriptRoot\VolumeEntry.cs" "$PSScriptRoot\Tray.cs" "$PSScriptRoot\SideEnd.cs"
exit $LASTEXITCODE
