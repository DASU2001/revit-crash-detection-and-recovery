<#
.SYNOPSIS
  Revit 实时监测仪表盘 v7（单窗口、实时刷新、无 txt/无控制台；抢救模式=恢复即保存后自动退回监视）。
.DESCRIPTION
  打开即进入实时仪表盘（唯一窗口）：
    - 每 2 秒刷新：是否卡死(判定灯)、CPU/内存/GDI/User句柄/系统可用内存/GPU占用温度、
      消息泵与弹窗可点性、journal 停写时长、反复卡死标记
    - 每 30 秒刷新：journal 取证 + Windows 事件 + 原因推断（显示在窗口内）
    - 【抢救模式】按钮：开启后先备份模型原文件+journal；盯守中一旦 Revit 恢复响应且无弹窗
      → 立即自动 Ctrl+S 保存 → 自动退出抢救模式回到日常监视（窗口内显示结果）
      有弹窗挡路/原文件备份失败 → 不盲发按键，窗口内提示人工处理
    - 全程绝不结束进程；除本窗口外不产生任何其它窗口（控制台由 .vbs 隐藏启动）
  命令行模式保留：-NoMenu 控制台报告 / -Json / -Action Rescue 无头抢救。
.OUTPUTS
  退出码(命令行模式): 0健康/未运行 2弹窗阻塞 3忙计算 4疑似死锁 5启动/未知 6间歇/反复
  抢救备份: <脚本目录>\revit_rescue_backup\<时间戳>\
.EXAMPLE
  wscript <工具目录>\检测Revit卡死.vbs          # 双击桌面快捷方式=无控制台仪表盘
  powershell ... -File check_revit_hang.ps1 -NoMenu
#>
param(
  [string]$ProcessName = 'Revit',
  [int]$Samples = 3,
  [int]$IntervalSeconds = 5,
  [double]$BusyCpuCores = 0.25,
  [int]$StartupGraceSeconds = 120,
  [switch]$Json,
  [string]$LogPath,
  [switch]$NoMenu,
  [ValidateSet('','Rescue')]
  [string]$Action = '',
  [int]$RescueMinutes = 30,
  [string]$ModelPath = ''
)

$ErrorActionPreference = 'Stop'
$script:bootLog = Join-Path $env:TEMP 'revit_dash_boot.log'
function LogBoot([string]$m){ try { ((Get-Date).ToString('HH:mm:ss')) + '  ' + $m | Out-File -LiteralPath $script:bootLog -Append -Encoding UTF8 } catch {} }
LogBoot "==== START pid=$PID PN=$ProcessName NoMenu=$($NoMenu.IsPresent) Json=$($Json.IsPresent) Action=$Action ===="
# 第一时间隐藏控制台窗口（可见启动时生效；隐藏启动无控制台则为空操作）
try {
  if (-not ('CHx' -as [type])) { Add-Type -TypeDefinition 'using System;using System.Runtime.InteropServices;public static class CHx{[DllImport("kernel32.dll")]public static extern IntPtr GetConsoleWindow();[DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int n);}' -ErrorAction SilentlyContinue }
  $c0=[CHx]::GetConsoleWindow(); if ($c0 -ne [IntPtr]::Zero) { [void][CHx]::ShowWindow($c0,0); [void][CHx]::ShowWindow($c0,6) }
} catch {}
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch {}
if ($Samples -lt 2) { $Samples = 2 }
if ($IntervalSeconds -lt 1) { $IntervalSeconds = 1 }
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
try { [AppDomain]::CurrentDomain.add_UnhandledException({ param($s,$e) try { LogBoot ("UNHANDLED: " + $e.ExceptionObject.ToString()) } catch {} }) } catch {}
try { [System.Windows.Forms.Application]::add_ThreadException({ param($s,$e) try { LogBoot ("THREAD EXC: " + $e.Exception.ToString()) } catch {} }) } catch {}
try { [System.Windows.Forms.Application]::set_UnhandledExceptionMode([System.Windows.Forms.UnhandledExceptionMode]::CatchException) } catch {}

# ---------- Win32 ----------
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class HangWinInfo {
  public IntPtr Hwnd; public string Title; public string Class; public bool Visible; public bool Enabled;
}
[StructLayout(LayoutKind.Sequential)]
public struct MEMSTATUSEX {
  public uint dwLength; public uint dwMemoryLoad;
  public ulong ullTotalPhys; public ulong ullAvailPhys;
  public ulong ullTotalPageFile; public ulong ullAvailPageFile;
  public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
}
public static class HangNative {
  public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
  [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr hProcess, uint flags);
  [DllImport("kernel32.dll", SetLastError=true)] public static extern bool GlobalMemoryStatusEx(ref MEMSTATUSEX lpBuffer);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int nCmdShow);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
  [DllImport("kernel32.dll", SetLastError=true)] public static extern bool FreeConsole();

  public static List<HangWinInfo> WindowsOf(uint pid) {
    var list = new List<HangWinInfo>();
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid) {
        var sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity);
        var cb = new StringBuilder(256); GetClassName(h, cb, cb.Capacity);
        list.Add(new HangWinInfo { Hwnd=h, Title=sb.ToString(), Class=cb.ToString(),
                                   Visible=IsWindowVisible(h), Enabled=IsWindowEnabled(h) });
      }
      return true;
    }, IntPtr.Zero);
    return list;
  }
}
"@

function Test-MessagePump([IntPtr]$h) {
  if ($h -eq [IntPtr]::Zero) { return $null }
  $res = [IntPtr]::Zero
  $ok = [HangNative]::SendMessageTimeout($h, 0, [IntPtr]::Zero, [IntPtr]::Zero, 2, 1200, [ref]$res)
  return ($ok -ne [IntPtr]::Zero)
}
function Shorten([string]$s, [int]$n) {
  if ($null -eq $s) { return $null }
  $s = ($s -replace '\s+', ' ').Trim()
  if ($s.Length -gt $n) { return $s.Substring(0, $n) + '...' }
  return $s
}
function Get-NewestJournal {
  try {
    $root = Join-Path $env:LOCALAPPDATA 'Autodesk\Revit'
    if (-not (Test-Path -LiteralPath $root)) { return $null }
    $f = Get-ChildItem -Path (Join-Path $root '*\Journals\journal.*.txt') -ErrorAction SilentlyContinue |
         Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($f) { return @{ Path=$f.FullName; MTime=$f.LastWriteTime; Length=$f.Length } }
  } catch {}
  return $null
}
function Read-JournalText([string]$path) {
  $fs = [System.IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
  $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::Default)
  $t = $sr.ReadToEnd(); $sr.Close()
  return $t
}
function Get-JournalEvidence {
  try {
    $j = Get-NewestJournal
    if (-not $j) { return $null }
    $txt = Read-JournalText $j.Path
    $lines = @($txt -split "`r?`n" | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return $null }
    $err = @($lines | Where-Object { (($_ -match 'API_ERROR') -and ($_ -match 'xception|fail')) -or ($_ -match 'Fatal|Managed exception|access violation|\w+Exception\b') } | Select-Object -Last 3)
    $gaps = @(); $prevT = $null; $prevIdx = -1
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    for ($i = 0; $i -lt $lines.Count; $i++) {
      $m = [regex]::Match($lines[$i], "^'[HEC] (\d{2}-[A-Za-z]{3}-\d{4} \d{2}:\d{2}:\d{2}\.\d{3})")
      if ($m.Success) {
        $t = $null
        try { $t = [datetime]::ParseExact($m.Groups[1].Value, 'dd-MMM-yyyy HH:mm:ss.fff', $inv) } catch {}
        if ($t) {
          if ($prevT) {
            $gap = ($t - $prevT).TotalSeconds
            if ($gap -gt 5) {
              $ctx = ''
              for ($k = $prevIdx + 1; $k -lt [Math]::Min($prevIdx + 4, $lines.Count); $k++) { if ($lines[$k].Trim()) { $ctx = $lines[$k]; break } }
              $gaps += @{ GapSec=[math]::Round($gap); At=$prevT.ToString('HH:mm:ss'); Context=(Shorten $ctx 100) }
            }
          }
          $prevT = $t; $prevIdx = $i
        }
      }
    }
    $model = $null
    $m2 = [regex]::Match($txt, 'Adler Checksum: 0x[0-9a-fA-F]+ \[([^\]]+\.rvt)\]')
    if ($m2.Success) { $model = $m2.Groups[1].Value }
    if (-not $model) { $m3 = [regex]::Match($txt, 'LastSavePath: (.+?\.rvt) '); if ($m3.Success) { $model = $m3.Groups[1].Value } }
    $saveIdx = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if (($lines[$i] -match 'ID_FILE_SAVE|Jrn\.Data "Save"|FileSave|SaveAs|SynchronizeWithCentral') -and ($lines[$i] -notmatch 'Replacing command id')) { $saveIdx = $i } }
    $start = $saveIdx + 1; $cmdsAfter = 0
    if ($start -lt $lines.Count) { $cmdsAfter = @($lines[$start..($lines.Count-1)] | Where-Object { $_ -match 'Jrn\.Command' }).Count }
    $risk = '低'; $riskNote = "最后保存后命令数 $cmdsAfter"
    if ($saveIdx -lt 0) { $riskNote = "无保存记录，打开后命令数 $cmdsAfter"; if ($cmdsAfter -gt 0) { $risk = '中' } }
    if ($cmdsAfter -gt 20) { $risk = '高' } elseif ($cmdsAfter -gt 0 -and $risk -eq '低') { $risk = '中' }
    $linkHints = @($lines | Where-Object { $_ -match 'unresolved|could not be found|failed to load|missing link|未解析|找不到|无法加载' } | Select-Object -Last 2)
    return @{
      Path=$j.Path; Errors=@($err | ForEach-Object { Shorten $_ 160 })
      LastLine=(Shorten $lines[-1] 120)
      Gaps=@($gaps | Sort-Object { $_.GapSec } -Descending | Select-Object -First 2)
      ModelPath=$model; UnsavedRisk=$risk; UnsavedRiskNote=$riskNote
      LinkHints=@($linkHints | ForEach-Object { Shorten $_ 120 })
    }
  } catch { return $null }
}
function Classify-FaultModule([string]$name, [string]$modulePath, [string]$appPath) {
  $n = $name.ToLower()
  if ($n -match 'nvwgf2umx|nvoglv64|nvd3dumx|atidxx64|amdxx64|igd10iumd64|igd11iumd64|igdkmd64|d3d10warp') { return '显卡驱动模块' }
  if ($n -match '^(ntdll|kernelbase|kernel32|user32|win32u|gdi32full|combase|ole32|msvcrt)\.dll$') { return '系统核心(表面位置)' }
  if ($n -match 'ucrtbase|msvcp140|vcruntime140|msvcr\d') { return 'VC++运行库' }
  if ($n -match '^(clr|mscorwks|coreclr)\.dll$') { return '.NET运行时' }
  if ($modulePath -and $modulePath -match '\\Windows\\') { return '系统组件' }
  if ($modulePath -and $appPath) {
    $appDir = Split-Path $appPath -Parent
    if ($modulePath.StartsWith($appDir, [StringComparison]::OrdinalIgnoreCase)) { return 'Revit自身模块' }
  }
  if ($modulePath) { return '第三方模块(插件/注入嫌疑)' }
  return '未知模块'
}
function Interpret-ExCode([string]$code) {
  $c = $code.ToLower()
  if ($c -notmatch '^0x') { $c = '0x' + $c }
  $c = $c -replace '^0x0+', '0x'
  switch ($c) {
    '0xc0000005' { return '访问违规(插件/注入触碰非法内存)' }
    '0xc0000374' { return '堆损坏(多为插件/注入)' }
    '0xe0434352' { return '.NET未处理异常' }
    '0xc0000409' { return 'fail-fast自终止' }
    '0xc00000fd' { return '栈溢出/死循环' }
    '0xc0000142' { return 'DLL初始化失败' }
    default { return "异常 $code" }
  }
}
function Get-RevitEvents {
  $out = @{ Crashes = @(); Hangs = @(); Radar = 0 }
  try {
    $ev = Get-WinEvent -FilterHashtable @{LogName='Application'; Id=1000,1001,1002; StartTime=(Get-Date).AddHours(-24)} -MaxEvents 300 -ErrorAction SilentlyContinue
    foreach ($e in $ev) {
      $pr = @($e.Properties | ForEach-Object { [string]$_.Value })
      $tm = $e.TimeCreated.ToString('MM-dd HH:mm')
      if ($e.Id -eq 1000 -and $pr.Count -ge 12 -and $pr[0] -match 'Revit') {
        $ex = $pr[6]; if ($ex -match '^[0-9a-fA-F]{8}$') { $ex = '0x' + $ex }
        $out.Crashes += @{ Time=$tm; Module=$pr[3]; ExCode=$ex; ExMeaning=(Interpret-ExCode $ex); ModuleClass=(Classify-FaultModule $pr[3] $pr[11] $pr[10]) }
      } elseif ($e.Id -eq 1001 -and $pr.Count -ge 6 -and $pr[5] -match 'Revit') { $out.Hangs += @{ Time=$tm; Kind=$pr[2] } }
      elseif ($e.Id -eq 1002 -and $pr.Count -ge 1 -and $pr[0] -match 'Revit') { $out.Hangs += @{ Time=$tm; Kind='AppHang' } }
    }
  } catch {}
  try {
    $ev2 = Get-WinEvent -FilterHashtable @{LogName='System'; ProviderName='Microsoft-Windows-Resource-Exhaustion-Detector'; StartTime=(Get-Date).AddHours(-24)} -MaxEvents 50 -ErrorAction SilentlyContinue
    $out.Radar = @($ev2 | Where-Object { $_.Message -match 'Revit' }).Count
  } catch {}
  return $out
}
function Get-GpuUsage {
  $exe = 'C:\Windows\System32\nvidia-smi.exe'
  if (-not (Test-Path $exe)) { $exe = (Get-Command nvidia-smi -ErrorAction SilentlyContinue).Source }
  if (-not $exe) { return $null }
  try {
    $o = & $exe --query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits 2>$null
    if ($o) {
      $p = ($o | Select-Object -First 1) -split ','
      if ($p.Count -ge 4) { return @{ Util=[int]$p[0].Trim(); MemUsed=[int]$p[1].Trim(); MemTotal=[int]$p[2].Trim(); Temp=[int]$p[3].Trim() } }
    }
  } catch {}
  return $null
}
function Get-FreeRamGB {
  $m = New-Object MEMSTATUSEX
  $m.dwLength = [System.Runtime.InteropServices.Marshal]::SizeOf($m)
  if ([HangNative]::GlobalMemoryStatusEx([ref]$m)) { return [math]::Round($m.ullAvailPhys/1GB,1) }
  return $null
}
function Get-HAState {
  try {
    $jj = Get-NewestJournal
    if (-not $jj) { return $null }
    $verDir = Split-Path (Split-Path (Split-Path $jj.Path -Parent) -Parent) -Leaf
    $ini = Join-Path $env:APPDATA "Autodesk\Revit\$verDir\Revit.ini"
    if (-not (Test-Path -LiteralPath $ini)) { return @{ Exists=$false; Value=$null } }
    $b = [System.IO.File]::ReadAllBytes($ini)
    $enc = [System.Text.Encoding]::Default; $skip = 0
    if ($b.Length -ge 2 -and $b[0] -eq 0xFF -and $b[1] -eq 0xFE) { $enc=[System.Text.Encoding]::Unicode; $skip=2 }
    elseif ($b.Length -ge 3 -and $b[0] -eq 0xEF) { $skip=3 }
    $txt = $enc.GetString($b, $skip, $b.Length - $skip)
    $inG = $false; $val = $null
    foreach ($ln in ($txt -split "`r?`n")) {
      if ($ln -match '^\s*\[Graphics\]') { $inG = $true; continue }
      if ($inG -and $ln -match '^\s*\[') { break }
      if ($inG -and $ln -match '^\s*UseGraphicsHardware\s*=\s*(\d+)') { $val = $Matches[1]; break }
    }
    return @{ Exists=$true; Value=$val }
  } catch { return $null }
}
function Build-Causes($m0, $events, $envFacts, $ha, $verYear, $ramNeedGB) {
  $causes = New-Object System.Collections.ArrayList
  $addinEv = @()
  if ($m0.JournalErrors.Count) { $addinEv += "journal错误: $($m0.JournalErrors[-1])" }
  foreach ($c in $events.Crashes) {
    if ($c.ModuleClass -match '第三方') { $addinEv += "崩溃模块第三方: $($c.Module)" }
    if ($c.ExCode -match 'c0000374') { $addinEv += '堆损坏c0000374(插件/注入)' }
  }
  if ($addinEv.Count) { [void]$causes.Add(@{ Cause='第三方插件/注入异常'; Evidence=$addinEv }) }
  $gfxEv = @()
  foreach ($c in $events.Crashes) { if ($c.ModuleClass -eq '显卡驱动模块') { $gfxEv += "崩溃模块显卡驱动: $($c.Module)" } }
  $newGpu = $false
  if ($envFacts.Gpu -match 'RTX\s*(20|30|40|50)|GTX\s*16|RX\s*(5|6|7|9)\d{3}|Arc\s*[AB]') { $newGpu = $true }
  $haOn = (-not $ha) -or (-not $ha.Exists) -or ($ha.Value -ne '0')
  if ($newGpu -and $verYear -and [int]$verYear -le 2021 -and $haOn) { $gfxEv += "新显卡 x 老Revit$verYear x 硬件加速开启" }
  if ($m0.JournalLastLine -match 'GraphicsMgr|ViewManip|D3D') { $gfxEv += 'journal停在图形管线' }
  if ($gfxEv.Count) { [void]$causes.Add(@{ Cause='显卡/硬件加速兼容'; Evidence=$gfxEv }) }
  $memEv = @()
  if ($events.Radar) { $memEv += "RADAR资源耗尽预警 $($events.Radar) 条" }
  if ($ramNeedGB -and $envFacts.TotalRamGB -and $ramNeedGB -gt $envFacts.TotalRamGB) { $memEv += "需求${ramNeedGB}GB>物理$($envFacts.TotalRamGB)GB" }
  if ($memEv.Count) { [void]$causes.Add(@{ Cause='内存压力'; Evidence=$memEv }) }
  if ($m0.GDI -and $m0.GDI -gt 8000) { [void]$causes.Add(@{ Cause='GDI接近上限'; Evidence=@("GDI=$($m0.GDI)") }) }
  if ($m0.LinkHints.Count) { [void]$causes.Add(@{ Cause='缺失链接/未解析参照'; Evidence=$m0.LinkHints }) }
  if ($causes.Count -eq 0) { [void]$causes.Add(@{ Cause='暂无明确指向'; Evidence=@('无强证据') }) }
  return $causes
}

# ---------- 单次快速采样（仪表盘每 tick 用） ----------
function Get-FastSample {
  $p = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
  if (-not $p) { return $null }
  $s = @{ Pid=$p.Id; Title=''; Cpu=$null; WS=$null; Priv=$null; GDI=$null; User=$null; Uptime=$null
          Responding=$null; Pump=$null; Modal=$false; DlgPump=$false; HungWin=0; VisWin=0; DlgTitles=@() }
  try { $s.Title = $p.MainWindowTitle } catch {}
  try { $s.Cpu = $p.TotalProcessorTime.TotalSeconds } catch {}
  try { $s.WS = [math]::Round($p.WorkingSet64/1MB) } catch {}
  try { $s.Priv = [math]::Round($p.PrivateMemorySize64/1MB) } catch {}
  try { $s.GDI = [HangNative]::GetGuiResources($p.Handle,0); $s.User = [HangNative]::GetGuiResources($p.Handle,1) } catch {}
  try { $s.Uptime = ((Get-Date) - $p.StartTime).TotalSeconds } catch {}
  try { $s.Responding = $p.Responding } catch {}
  $mainH = [IntPtr]::Zero; try { $mainH = $p.MainWindowHandle } catch {}
  $s.Pump = Test-MessagePump $mainH
  $wins = [HangNative]::WindowsOf([uint32]$p.Id)
  $visible = @($wins | Where-Object { $_.Visible })
  $s.VisWin = $visible.Count
  $mainEnabled = $null
  $mw = $visible | Where-Object { $_.Hwnd -eq $mainH } | Select-Object -First 1
  if ($mw) { $mainEnabled = $mw.Enabled }
  $dlg = @($visible | Where-Object { $_.Class -eq '#32770' })
  $other = @($visible | Where-Object { $_.Hwnd -ne $mainH })
  $s.Modal = ($dlg.Count -gt 0) -or (($mainEnabled -eq $false) -and ($other.Count -gt 0))
  $s.DlgTitles = @($dlg | ForEach-Object { $_.Title }) + @($other | Where-Object { $mainEnabled -eq $false } | ForEach-Object { $_.Title })
  $wp = @{}
  foreach ($w in $visible) { $wp[$w.Hwnd] = (Test-MessagePump $w.Hwnd) }
  $cand = @($visible | Where-Object { ($_.Class -eq '#32770') -or (($mainEnabled -eq $false) -and ($_.Hwnd -ne $mainH)) })
  foreach ($w in $cand) { if ($wp[$w.Hwnd] -eq $true) { $s.DlgPump = $true } }
  $s.HungWin = @($visible | Where-Object { $wp[$_.Hwnd] -ne $true }).Count
  return $s
}
function Get-Verdict($s, $cpuRate, $prevVerdict) {
  if (-not $s) { return @{ V='NONE'; Z='未运行'; C=[System.Drawing.Color]::Gray; A='未找到 Revit 进程。' } }
  $ok = ($s.Responding -eq $true) -or ($s.Pump -eq $true)
  if ($ok) {
    if ($s.Modal -and -not $s.DlgPump) { return @{ V='HUNG'; Z='疑似死锁(弹窗冻死)'; C=[System.Drawing.Color]::Firebrick; A='弹窗与主窗口均无响应。可开启抢救模式。' } }
    if ($s.Modal -and $s.DlgPump) { return @{ V='DIALOG'; Z='弹窗阻塞(可点)'; C=[System.Drawing.Color]::Goldenrod; A='切到 Revit 点掉弹窗后立即 Ctrl+S。' } }
    return @{ V='HEALTHY'; Z='健康'; C=[System.Drawing.Color]::SeaGreen; A='响应正常。' }
  }
  if ($s.Uptime -ne $null -and $s.Uptime -lt $StartupGraceSeconds) { return @{ V='STARTING'; Z='启动宽限期'; C=[System.Drawing.Color]::Gray; A='启动不足宽限期，暂不判定。' } }
  if ($s.Modal -and $s.DlgPump) { return @{ V='DIALOG'; Z='弹窗阻塞(可点)'; C=[System.Drawing.Color]::Goldenrod; A='点掉弹窗后立即 Ctrl+S。' } }
  if ($s.Modal) { return @{ V='HUNG'; Z='疑似死锁(弹窗冻死)'; C=[System.Drawing.Color]::Firebrick; A='全窗口冻死。可开启抢救模式盯守恢复。' } }
  if (($cpuRate -ne $null -and $cpuRate -ge $BusyCpuCores)) { return @{ V='BUSY'; Z='忙计算/疑似死循环'; C=[System.Drawing.Color]::DarkOrange; A='高负载长操作，多半会自行恢复。建议开启抢救模式。' } }
  return @{ V='HUNG'; Z='疑似死锁'; C=[System.Drawing.Color]::Firebrick; A='无响应且低活动。可开启抢救模式盯守恢复。' }
}

# ---------- 抢救备份 ----------
function New-RescueBackup {
  $bk = Join-Path (Join-Path $scriptDir 'revit_rescue_backup') ((Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Path $bk -Force | Out-Null
  $j = Get-NewestJournal
  if ($j) {
    try {
      $fs = [System.IO.File]::Open($j.Path,'Open','Read','ReadWrite')
      $dst = [System.IO.File]::Create((Join-Path $bk 'journal_backup.txt'))
      $fs.CopyTo($dst); $dst.Close(); $fs.Close()
    } catch {}
  }
  $mp = $ModelPath
  if (-not $mp) { $jev = Get-JournalEvidence; if ($jev) { $mp = $jev.ModelPath } }
  $ok = $false
  if ($mp -and (Test-Path -LiteralPath $mp)) {
    try { Copy-Item -LiteralPath $mp -Destination (Join-Path $bk (Split-Path $mp -Leaf)) -ErrorAction Stop; $ok = $true } catch {}
  }
  return @{ Dir=$bk; ModelOk=$ok; ModelPath=$mp }
}

# ---------- 无头抢救（命令行 -Action Rescue） ----------
function Invoke-RescueHeadless([int]$minutes) {
  $p = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
  if (-not $p) { return '进程不存在。' }
  $bk = New-RescueBackup
  $deadline = (Get-Date).AddMinutes($minutes); $checks = 0
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 10; $checks++
    $p = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { return "进程已退出。journal 备份: $($bk.Dir)" }
    $s = Get-FastSample
    $ok = ($s.Responding -eq $true) -or ($s.Pump -eq $true)
    if ($ok) {
      if ($s.Modal) { return "已恢复但有弹窗，请处理后手动 Ctrl+S。备份: $($bk.Dir)" }
      if (-not $bk.ModelOk) { return "已恢复但原文件未备份，请手动 Ctrl+S。备份: $($bk.Dir)" }
      $ws = New-Object -ComObject WScript.Shell
      [void]$ws.AppActivate($p.Id); Start-Sleep -Milliseconds 600; $ws.SendKeys('^s')
      return "已恢复并自动 Ctrl+S 保存。备份: $($bk.Dir)"
    }
  }
  return "$minutes 分钟未恢复。进程未动。备份: $($bk.Dir)"
}

# ---------- 控制台报告模式（-NoMenu / -Json） ----------
function Invoke-ConsoleReport {
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  $smpList = @()
  for ($i = 0; $i -lt $Samples; $i++) {
    if ($i -gt 0) { Start-Sleep -Seconds $IntervalSeconds }
    $smpList += ,(Get-FastSample)
  }
  $sw.Stop()
  $s = $smpList[-1]
  $cpuRate = $null
  $cs = @($smpList | Where-Object { $_ -and $_.Cpu -ne $null })
  if ($cs.Count -ge 2) { $dt = $sw.Elapsed.TotalSeconds; if ($dt -gt 0) { $cpuRate = [math]::Round(($cs[-1].Cpu - $cs[0].Cpu)/$dt,3) } }
  $statePath = Join-Path $env:TEMP 'revit_hang_state.json'
  $prev = $null
  if (Test-Path $statePath) { try { $o = Get-Content $statePath -Raw -Encoding UTF8 | ConvertFrom-Json; if ($s -and $o.PSObject.Properties["$($s.Pid)"]) { $prev = $o.PSObject.Properties["$($s.Pid)"].Value.Verdict } } catch {} }
  $v = Get-Verdict $s $cpuRate $prev
  $jev = $null; $events = $null; $envFacts = $null; $causes = @()
  if ($s -and $v.V -ne 'HEALTHY' -and $ProcessName -eq 'Revit') {
    $jev = Get-JournalEvidence; $events = Get-RevitEvents
    $envFacts = @{ Gpu=(Get-CimInstance Win32_VideoController -EA SilentlyContinue | Select-Object -First 1).Name; TotalRamGB=[math]::Round((Get-CimInstance Win32_ComputerSystem -EA SilentlyContinue).TotalPhysicalMemory/1GB,1) }
    $ramNeed = $null
    if ($jev -and $jev.ModelPath -and (Test-Path $jev.ModelPath)) { $ramNeed = [math]::Round((Get-Item $jev.ModelPath).Length/1MB*20/1024+4,1) }
    $m0 = @{ JournalErrors=$jev.Errors; JournalLastLine=$jev.LastLine; GDI=$s.GDI; LinkHints=$jev.LinkHints }
    $causes = Build-Causes $m0 $events $envFacts (Get-HAState) $null $ramNeed
  }
  $code = switch ($v.V) { 'HEALTHY' {0} 'NONE' {0} 'DIALOG' {2} 'BUSY' {3} 'HUNG' {4} 'STARTING' {5} default {6} }
  if ($Json) {
    $out = [pscustomobject]@{ ProcessName=$ProcessName; Verdict=$v.V; VerdictZh=$v.Z; Advice=$v.A; CpuRateCores=$cpuRate; Sample=$s; Causes=$causes } | ConvertTo-Json -Depth 6
    Write-Output $out
  } else {
    $L = @("================ Revit 监测报告 v7 ================", ("判定: {0}  CPU {1} 核" -f $v.Z, $cpuRate))
    if ($s) { $L += ("证据: 响应={0} 泵={1} 弹窗可点={2} 冻死窗口 {3}/{4} 内存 {5}MB GDI {6} 运行 {7}s" -f $s.Responding,$s.Pump,$s.DlgPump,$s.HungWin,$s.VisWin,$s.WS,$s.GDI,[math]::Round($s.Uptime)) }
    $L += ("建议: " + $v.A)
    foreach ($c in $causes) { $L += ("原因: {0} | {1}" -f $c.Cause, ($c.Evidence -join '; ')) }
    $L += "=================================================="
    $out = $L -join "`r`n"
    Write-Host $out
  }
  if ($LogPath) { try { [IO.File]::WriteAllText($LogPath, $out, (New-Object Text.UTF8Encoding $true)) } catch {} }
  try {
    $fileState = @{}
    if (Test-Path $statePath) { $o = Get-Content $statePath -Raw -Encoding UTF8 | ConvertFrom-Json; foreach ($pp in $o.PSObject.Properties) { $fileState[$pp.Name] = $pp.Value } }
    if ($s) { $fileState["$($s.Pid)"] = @{ Verdict=$v.V; Time=(Get-Date -Format 'MM-dd HH:mm'); Ts=[DateTimeOffset]::Now.ToUnixTimeSeconds() } }
    [IO.File]::WriteAllText($statePath, ($fileState | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $true))
  } catch {}
  return $code
}

# ---------- 实时仪表盘（唯一窗口） ----------
function Show-Dashboard {
  LogBoot "dash enter"
  # 隐藏并彻底脱离宿主控制台，使窗口从系统层面消失（而非隐藏到后台）
  try { $chq=[HangNative]::GetConsoleWindow(); if ($chq -ne [IntPtr]::Zero) { [void][HangNative]::ShowWindow($chq,0) }; [void][HangNative]::FreeConsole() } catch {}
  LogBoot "console hide+free done"
  $form = New-Object System.Windows.Forms.Form
  $form.Text = 'Revit 实时监测'
  $form.Size = New-Object System.Drawing.Size(780, 600)
  $form.StartPosition = 'CenterScreen'
  $form.FormBorderStyle = 'FixedDialog'; $form.MaximizeBox = $false
  $form.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 9)

  $lamp = New-Object System.Windows.Forms.Panel
  $lamp.Location = New-Object System.Drawing.Point(14, 14); $lamp.Size = New-Object System.Drawing.Size(22, 22)
  $lamp.BackColor = [System.Drawing.Color]::Gray
  $form.Controls.Add($lamp)
  $lblVerdict = New-Object System.Windows.Forms.Label
  $lblVerdict.Location = New-Object System.Drawing.Point(44, 10); $lblVerdict.Size = New-Object System.Drawing.Size(420, 30)
  $lblVerdict.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 13, [System.Drawing.FontStyle]::Bold)
  $lblVerdict.Text = '初始化…'
  $form.Controls.Add($lblVerdict)
  $lblTime = New-Object System.Windows.Forms.Label
  $lblTime.Location = New-Object System.Drawing.Point(480, 16); $lblTime.Size = New-Object System.Drawing.Size(270, 20)
  $lblTime.TextAlign = 'MiddleRight'
  $form.Controls.Add($lblTime)

  $lblTitle = New-Object System.Windows.Forms.Label
  $lblTitle.Location = New-Object System.Drawing.Point(14, 46); $lblTitle.Size = New-Object System.Drawing.Size(740, 20)
  $form.Controls.Add($lblTitle)

  $gbHw = New-Object System.Windows.Forms.GroupBox
  $gbHw.Text = '硬件占用（实时）'; $gbHw.Location = New-Object System.Drawing.Point(14, 72); $gbHw.Size = New-Object System.Drawing.Size(740, 96)
  $form.Controls.Add($gbHw)
  $lblHw1 = New-Object System.Windows.Forms.Label; $lblHw1.Location = New-Object System.Drawing.Point(12, 22); $lblHw1.Size = New-Object System.Drawing.Size(716, 20); $gbHw.Controls.Add($lblHw1)
  $lblHw2 = New-Object System.Windows.Forms.Label; $lblHw2.Location = New-Object System.Drawing.Point(12, 44); $lblHw2.Size = New-Object System.Drawing.Size(716, 20); $gbHw.Controls.Add($lblHw2)
  $lblHw3 = New-Object System.Windows.Forms.Label; $lblHw3.Location = New-Object System.Drawing.Point(12, 66); $lblHw3.Size = New-Object System.Drawing.Size(716, 20); $gbHw.Controls.Add($lblHw3)

  $gbEv = New-Object System.Windows.Forms.GroupBox
  $gbEv.Text = '响应证据（实时）'; $gbEv.Location = New-Object System.Drawing.Point(14, 174); $gbEv.Size = New-Object System.Drawing.Size(740, 76)
  $form.Controls.Add($gbEv)
  $lblEv1 = New-Object System.Windows.Forms.Label; $lblEv1.Location = New-Object System.Drawing.Point(12, 22); $lblEv1.Size = New-Object System.Drawing.Size(716, 20); $gbEv.Controls.Add($lblEv1)
  $lblEv2 = New-Object System.Windows.Forms.Label; $lblEv2.Location = New-Object System.Drawing.Point(12, 44); $lblEv2.Size = New-Object System.Drawing.Size(716, 20); $gbEv.Controls.Add($lblEv2)

  $gbCause = New-Object System.Windows.Forms.GroupBox
  $gbCause.Text = '原因推断（每30秒刷新）'; $gbCause.Location = New-Object System.Drawing.Point(14, 256); $gbCause.Size = New-Object System.Drawing.Size(740, 110)
  $form.Controls.Add($gbCause)
  $lblCause = New-Object System.Windows.Forms.Label; $lblCause.Location = New-Object System.Drawing.Point(12, 20); $lblCause.Size = New-Object System.Drawing.Size(716, 82); $gbCause.Controls.Add($lblCause)

  $lblAdvice = New-Object System.Windows.Forms.Label
  $lblAdvice.Location = New-Object System.Drawing.Point(14, 372); $lblAdvice.Size = New-Object System.Drawing.Size(740, 34)
  $form.Controls.Add($lblAdvice)

  $btnRescue = New-Object System.Windows.Forms.Button
  $btnRescue.Text = '开启抢救模式（恢复即自动保存）'
  $btnRescue.Location = New-Object System.Drawing.Point(14, 412); $btnRescue.Size = New-Object System.Drawing.Size(360, 40)
  $btnRescue.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 10, [System.Drawing.FontStyle]::Bold)
  $form.Controls.Add($btnRescue)
  $btnExit = New-Object System.Windows.Forms.Button
  $btnExit.Text = '退出'; $btnExit.Location = New-Object System.Drawing.Point(390, 412); $btnExit.Size = New-Object System.Drawing.Size(120, 40)
  $form.Controls.Add($btnExit)
  $lblStatus = New-Object System.Windows.Forms.Label
  $lblStatus.Location = New-Object System.Drawing.Point(14, 460); $lblStatus.Size = New-Object System.Drawing.Size(740, 60)
  $lblStatus.Text = '日常监视中。抢救模式开启后：恢复响应→自动Ctrl+S→自动退回监视。'
  $form.Controls.Add($lblStatus)

  $ST = @{ RescueOn=$false; Bk=$null; CpuHist=(New-Object System.Collections.ArrayList); LastCpu=$null; LastT=$null
          Tick=0; Busy=$false; Gpu=$null; GpuT=[datetime]::MinValue; FreeRam=$null; CausesTxt='（等待首次刷新）'
          PrevVerdict=$null; JournalMTime=$null }
  $statePath = Join-Path $env:TEMP 'revit_hang_state.json'
  if (Test-Path $statePath) { try { $o = Get-Content $statePath -Raw -Encoding UTF8 | ConvertFrom-Json; $ST.PrevObj = $o } catch {} }

  $timer = New-Object System.Windows.Forms.Timer
  $timer.Interval = 2000
  $timer.Add_Tick({
    if ($ST.Busy) { return }
    $ST.Busy = $true
    try {
      $now = Get-Date
      $s = Get-FastSample
      $cpuRate = $null
      if ($s -and $s.Cpu -ne $null) {
        if ($ST.LastCpu -ne $null -and $ST.LastT) {
          $dt = ($now - $ST.LastT).TotalSeconds
          if ($dt -gt 0.5) { $cpuRate = ($s.Cpu - $ST.LastCpu)/$dt }
        }
        $ST.LastCpu = $s.Cpu; $ST.LastT = $now
        [void]$ST.CpuHist.Add(@{ T=$now; R=$cpuRate })
        while ($ST.CpuHist.Count -gt 6) { $ST.CpuHist.RemoveAt(0) }
      }
      $rateAvg = $null
      $rr = @($ST.CpuHist | Where-Object { $_.R -ne $null } | ForEach-Object { $_.R })
      if ($rr.Count -ge 2) { $rateAvg = ($rr | Measure-Object -Average).Average }
      $prevV = $null
      if ($s -and $ST.PrevObj -and $ST.PrevObj.PSObject.Properties["$($s.Pid)"]) { $prevV = $ST.PrevObj.PSObject.Properties["$($s.Pid)"].Value.Verdict }
      $v = Get-Verdict $s $rateAvg $prevV
      $lamp.BackColor = $v.C
      $lblVerdict.Text = $v.Z
      $lblTime.Text = $now.ToString('HH:mm:ss') + '  每2秒刷新'
      if ($s) {
        $lblTitle.Text = "PID $($s.Pid)  " + (Shorten $s.Title 90)
        $cpuPct = $null; if ($rateAvg -ne $null) { $cpuPct = [math]::Round($rateAvg/[Environment]::ProcessorCount*100,1) }
        $lblHw1.Text = ("CPU(整机): {0}%   进程内存: {1} MB (私有 {2} MB)   GDI: {3}   User句柄: {4}" -f $(if($cpuPct -ne $null){$cpuPct}else{'--'}), $s.WS, $s.Priv, $s.GDI, $s.User)
        if (($now - $ST.GpuT).TotalSeconds -gt 5) { $ST.Gpu = Get-GpuUsage; $ST.GpuT = $now; $ST.FreeRam = Get-FreeRamGB }
        $gpuTxt = 'GPU: 无nvidia-smi'
        if ($ST.Gpu) { $gpuTxt = ("GPU: 占用{0}%  显存{1}/{2}MB  温度{3}C" -f $ST.Gpu.Util, $ST.Gpu.MemUsed, $ST.Gpu.MemTotal, $ST.Gpu.Temp) }
        $lblHw2.Text = ("系统可用内存: {0} GB   {1}" -f $ST.FreeRam, $gpuTxt)
        $jj = Get-NewestJournal
        $jage = $null; if ($jj) { $jage = [math]::Round(($now - $jj.MTime).TotalMinutes,1) }
        $lblHw3.Text = ("journal 停写: {0} 分钟   运行时长: {1} 分钟   采样CPU速率: {2} 核" -f $jage, $(if($s.Uptime -ne $null){[math]::Round($s.Uptime/60,1)}else{'--'}), $(if($rateAvg -ne $null){[math]::Round($rateAvg,2)}else{'--'}))
        $lblEv1.Text = ("主窗口消息泵: {0}   系统挂起标记: {1}   冻死窗口: {2}/{3}" -f $(if($s.Pump -eq $true){'通过'}elseif($s.Pump -eq $false){'超时'}else{'无窗口'}), $(if($s.Responding -eq $false){'是'}else{'否'}), $s.HungWin, $s.VisWin)
        $dlgTxt = '无'
        if ($s.DlgTitles.Count) { $dlgTxt = (Shorten ($s.DlgTitles -join '|') 60) + $(if($s.DlgPump){' [可点]'}else{' [冻死]'}) }
        $recTxt = ''
        if ($prevV -and @('HUNG','BUSY','UNSTABLE','DIALOG') -contains $prevV -and @('HUNG','BUSY','UNSTABLE','DIALOG') -contains $v.V) { $recTxt = '  [反复卡死]' }
        $lblEv2.Text = ("模态弹窗: {0}{1}" -f $dlgTxt, $recTxt)
      } else {
        $lblTitle.Text = '未找到 Revit 进程'
        $lblHw1.Text = 'CPU: --   内存: --   GDI: --'; $lblHw2.Text = ''; $lblHw3.Text = ''
        $lblEv1.Text = ''; $lblEv2.Text = ''
      }
      $lblAdvice.Text = $v.A
      $lblCause.Text = $ST.CausesTxt

      # 抢救模式状态机
      if ($ST.RescueOn) {
        if (-not $s) {
          $ST.RescueOn = $false
          $btnRescue.Text = '开启抢救模式（恢复即自动保存）'
          $lblStatus.Text = "[$($now.ToString('HH:mm:ss'))] 进程已退出，抢救结束。journal 备份: $($ST.Bk.Dir)"
        } elseif (($s.Responding -eq $true) -or ($s.Pump -eq $true)) {
          if ($s.Modal) {
            $lblStatus.Text = "[$($now.ToString('HH:mm:ss'))] 已恢复但有弹窗挡路：请点掉弹窗，随后自动保存（抢救保持）。"
          } elseif (-not $ST.Bk.ModelOk) {
            $lblStatus.Text = "[$($now.ToString('HH:mm:ss'))] 已恢复但原文件未备份：请手动 Ctrl+S（抢救保持）。备份: $($ST.Bk.Dir)"
          } else {
            $ws = New-Object -ComObject WScript.Shell
            [void]$ws.AppActivate($s.Pid)
            Start-Sleep -Milliseconds 600
            $ws.SendKeys('^s')
            $ST.RescueOn = $false
            $btnRescue.Text = '开启抢救模式（恢复即自动保存）'
            $lblStatus.Text = "[$($now.ToString('HH:mm:ss'))] 已恢复响应并自动 Ctrl+S 保存完成 → 抢救模式自动退出，回到日常监视。原文件+journal 备份: $($ST.Bk.Dir)"
          }
        } else {
          $lblStatus.Text = "[$($now.ToString('HH:mm:ss'))] 抢救模式盯守中… Revit 仍无响应，恢复瞬间将自动保存。"
        }
      }

      # 慢刷新：每15 tick(30s) 或判定变化时
      $ST.Tick++
      if (($ST.Tick % 15) -eq 1 -or ($s -and $v.V -ne $ST.LastV)) {
        $ST.LastV = $v.V
        if ($s -and $v.V -ne 'HEALTHY' -and $ProcessName -eq 'Revit') {
          $jev = Get-JournalEvidence
          $events = Get-RevitEvents
          $gpuName = (Get-CimInstance Win32_VideoController -EA SilentlyContinue | Select-Object -First 1).Name
          $totRam = [math]::Round((Get-CimInstance Win32_ComputerSystem -EA SilentlyContinue).TotalPhysicalMemory/1GB,1)
          $ramNeed = $null
          if ($jev -and $jev.ModelPath -and (Test-Path $jev.ModelPath)) { $ramNeed = [math]::Round((Get-Item $jev.ModelPath).Length/1MB*20/1024+4,1) }
          $m0 = @{ JournalErrors=$(if($jev){$jev.Errors}else{@()}); JournalLastLine=$(if($jev){$jev.LastLine}else{$null}); GDI=$s.GDI; LinkHints=$(if($jev){$jev.LinkHints}else{@()}) }
          $causes = Build-Causes $m0 $events @{ Gpu=$gpuName; TotalRamGB=$totRam } (Get-HAState) $null $ramNeed
          $ct = @()
          foreach ($c in ($causes | Select-Object -First 3)) { $ct += ("{0}: {1}" -f $c.Cause, (Shorten ($c.Evidence -join '; ') 110)) }
          if ($jev -and $jev.Gaps.Count) { $ct += ("journal空洞: {0}s @ {1}" -f $jev.Gaps[0].GapSec, $jev.Gaps[0].At) }
          $ST.CausesTxt = ($ct -join "`r`n")
        } elseif ($v.V -eq 'HEALTHY') {
          $ST.CausesTxt = '健康，无需推断。'
        } else {
          $ST.CausesTxt = '（无进程）'
        }
        $lblCause.Text = $ST.CausesTxt
      }
    } catch {
      LogBoot "TICK EXC: $($_.Exception.Message)"
      $lblStatus.Text = "刷新异常: $($_.Exception.Message)"
    } finally { $ST.Busy = $false }
  })

  $btnRescue.Add_Click({
    if (-not $ST.RescueOn) {
      $ST.Bk = New-RescueBackup
      $ST.RescueOn = $true
      $btnRescue.Text = '停止抢救模式'
      $mo = if ($ST.Bk.ModelOk) { "模型已备份: $($ST.Bk.ModelPath)" } else { '警告: 模型原文件未能备份(路径未知/不可读)，恢复时只提示不自动保存' }
      $lblStatus.Text = "抢救模式开启。$mo  journal 备份: $($ST.Bk.Dir)"
    } else {
      $ST.RescueOn = $false
      $btnRescue.Text = '开启抢救模式（恢复即自动保存）'
      $lblStatus.Text = '抢救模式已手动停止，回到日常监视。'
    }
  })
  $btnExit.Add_Click({ $timer.Stop(); $form.Close() })
  $form.Add_FormClosed({
    $timer.Stop()
    try {
      $fileState = @{}
      if (Test-Path $statePath) { $o = Get-Content $statePath -Raw -Encoding UTF8 | ConvertFrom-Json; foreach ($pp in $o.PSObject.Properties) { $fileState[$pp.Name] = $pp.Value } }
      $s2 = Get-FastSample
      if ($s2) { $vv = Get-Verdict $s2 $null $null; $fileState["$($s2.Pid)"] = @{ Verdict=$vv.V; Time=(Get-Date -Format 'MM-dd HH:mm'); Ts=[DateTimeOffset]::Now.ToUnixTimeSeconds() } }
      [IO.File]::WriteAllText($statePath, ($fileState | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $true))
    } catch {}
  })
  # 隐藏宿主控制台窗口，确保除本仪表盘外无任何窗口
  try { $ch=[HangNative]::GetConsoleWindow(); if ($ch -ne [IntPtr]::Zero) { [void][HangNative]::ShowWindow($ch,0) } } catch {}
  LogBoot "controls built, starting timer + show"
  $timer.Start()
  [void]$form.Show()
  # 强制显示并置前（规避宿主以隐藏方式启动时窗口被抑制）
  try {
    [void][HangNative]::ShowWindow($form.Handle, 5)          # SW_SHOW
    if ([HangNative]::IsIconic($form.Handle)) { [void][HangNative]::ShowWindow($form.Handle, 9) } # SW_RESTORE
    [void][HangNative]::SetForegroundWindow($form.Handle)
  } catch {}
  LogBoot "before Application.Run (should block here while window visible)"
  [System.Windows.Forms.Application]::Run($form)
  LogBoot "Run returned = window closed"
}

# ---------- 入口 ----------
if ($Action -eq 'Rescue') {
  Write-Host (Invoke-RescueHeadless $RescueMinutes)
  exit 0
} elseif ($NoMenu -or $Json) {
  $code = Invoke-ConsoleReport
  exit $code
} else {
  LogBoot "GUI branch enter"
  # 每次启动先关掉遗留的同脚本 powershell 进程（精确匹配本脚本，绝不碰其它），保证单实例无残留
  try {
    $others = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
                Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match '-File\s+.*check_revit_hang\.ps1' })
    foreach ($op in $others) { LogBoot "stopping leftover pid=$($op.ProcessId)"; try { Stop-Process -Id $op.ProcessId -Force -ErrorAction SilentlyContinue } catch {} }
    if ($others.Count -gt 0) { Start-Sleep -Milliseconds 400 }
  } catch {}
  try {
    Show-Dashboard
  } catch {
    LogBoot "Show-Dashboard EXC: $($_.Exception.Message)"
    try { [System.Windows.Forms.MessageBox]::Show("仪表盘启动失败：$($_.Exception.Message)", 'Revit 实时监测', 'OK', 'Error') | Out-Null } catch {}
  }
  LogBoot "GUI exit normally"; exit 0
}