# Compila o Gamepad Doctor com o compilador C# que já vem no Windows (.NET Framework 4.x).
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /out:"$PSScriptRoot\GamepadDoctor.exe" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Core.dll `
    "$PSScriptRoot\GamepadDoctor.cs"
if ($LASTEXITCODE -eq 0) { Write-Output "OK: GamepadDoctor.exe gerado." }
