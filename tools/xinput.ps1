param([int]$Seconds = 10)
Add-Type @"
using System.Runtime.InteropServices;
public struct XG { public ushort Buttons; public byte LT; public byte RT; public short LX; public short LY; public short RX; public short RY; }
public struct XS { public uint Packet; public XG Pad; }
public static class XI { [DllImport("xinput1_4.dll")] public static extern uint XInputGetState(uint i, out XS s); }
"@
$names = @{0x1='Up';0x2='Down';0x4='Left';0x8='Right';0x10='Start';0x20='Back';0x40='LS';0x80='RS';0x100='LB';0x200='RB';0x1000='A';0x2000='B';0x4000='X';0x8000='Y'}
foreach ($i in 0..3) {
  $s = New-Object XS
  $r = [XI]::XInputGetState($i, [ref]$s)
  Write-Output ("Slot {0}: {1}" -f $i, $(if ($r -eq 0) {'conectado'} else {'vazio'}))
}
$last = @{}
$end = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $end) {
  foreach ($i in 0..3) {
    $s = New-Object XS
    if ([XI]::XInputGetState($i, [ref]$s) -ne 0) { continue }
    $p = $s.Pad
    $btn = ($names.Keys | Where-Object { $p.Buttons -band $_ } | Sort-Object | ForEach-Object { $names[$_] }) -join ','
    $line = "Slot $i | Botoes=[$btn] LT=$($p.LT) RT=$($p.RT) LS=($($p.LX),$($p.LY)) RS=($($p.RX),$($p.RY))"
    $key = "$btn|$([math]::Round($p.LT/32))|$([math]::Round($p.RT/32))|$([math]::Round($p.LX/8000))|$([math]::Round($p.LY/8000))|$([math]::Round($p.RX/8000))|$([math]::Round($p.RY/8000))"
    if ($last[$i] -ne $key) { $last[$i] = $key; Write-Output ("{0:HH:mm:ss.f} {1}" -f (Get-Date), $line) }
  }
  Start-Sleep -Milliseconds 30
}
