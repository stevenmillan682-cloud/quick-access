# 快速访问 · 编译脚本
# 只用 Windows 自带的 .NET Framework 4 编译器（csc.exe），不需要安装 Visual Studio 或任何 NuGet 包。
# 输出：build\快速访问.exe（不会动正在使用的正式版），编译完自动自检，报告在 build\selftest.txt
#   -SelfTestOnly          不编译，只自检（selftest.cmd 用）
#   -Plugins <文件夹>      自检时再加载这个文件夹里的插件（templates 里的模板总会一起检查）
param([switch]$SelfTestOnly, [string]$Plugins)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
Set-Location $src

function Run-SelfTest {
  $exe = Join-Path $src 'build\快速访问.exe'
  if (!(Test-Path $exe)) { Write-Host '还没有 build\快速访问.exe，先运行 build.cmd' -ForegroundColor Red; return 1 }
  $rep = Join-Path $src 'build\selftest.txt'
  if (Test-Path $rep) { Remove-Item $rep }
  $a = @('--selftest', '--plugins', '"' + (Join-Path $src 'templates') + '"', '--out', '"' + $rep + '"')
  if ($Plugins) { $a += @('--plugins', '"' + (Resolve-Path $Plugins).Path + '"') }
  Write-Host '自检中（在临时目录里把所有模块和插件跑一遍，不碰正在用的数据）…'
  $p = Start-Process -FilePath $exe -ArgumentList $a -WorkingDirectory $src -Wait -PassThru
  if (!(Test-Path $rep)) { Write-Host "自检没有出报告（退出码 $($p.ExitCode)）" -ForegroundColor Red; return 1 }
  $lines = Get-Content $rep -Encoding UTF8
  $lines | Where-Object { $_ -match '^\s+失败|^\s{10}' } | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  $last = $lines[-1]
  if ($p.ExitCode -eq 0) { Write-Host $last -ForegroundColor Green } else { Write-Host $last -ForegroundColor Red }
  Write-Host '完整报告：build\selftest.txt'
  return $p.ExitCode
}

if ($SelfTestOnly) { exit (Run-SelfTest) }

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (!(Test-Path "$fw\csc.exe")) { $fw = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319" }
if (!(Test-Path "$fw\csc.exe")) { Write-Host '找不到 .NET Framework 4 的 csc.exe' -ForegroundColor Red; exit 1 }
$wm = "$env:WINDIR\System32\WinMetadata"
if (!(Test-Path "$wm\Windows.Data.winmd")) { Write-Host '找不到 Windows 的 WinMetadata（需要 Windows 10/11）' -ForegroundColor Red; exit 1 }
New-Item -ItemType Directory -Force 'build' | Out-Null
# 所有 .cs 文件，用相对路径（避免中文路径在编译器里出问题）；build、plugins、templates 目录不参与
$files = Get-ChildItem -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(build|plugins|templates)\\' } |
         ForEach-Object { $_.FullName.Substring($src.Length + 1) }
$tmp = 'build\QuickAccess.exe'
if (Test-Path $tmp) { Remove-Item $tmp }
$cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/win32icon:assets\app.ico', "/out:$tmp",
          '/r:System.Web.Extensions.dll', "/r:$fw\System.IO.Compression.dll", "/r:$fw\System.IO.Compression.FileSystem.dll",
          '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
          # PDF 预览用 Windows 10/11 自带的 PDF 引擎（WinRT）：引用系统里的 winmd
          "/r:$fw\System.Runtime.dll", "/r:$wm\Windows.Foundation.winmd", "/r:$wm\Windows.Storage.winmd", "/r:$wm\Windows.Data.winmd") + $files
$out = & "$fw\csc.exe" @cscArgs 2>&1
$out | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0 -or !(Test-Path $tmp)) { Write-Host "编译失败（$($files.Count) 个源文件）" -ForegroundColor Red; exit 1 }
Move-Item $tmp 'build\快速访问.exe' -Force
Write-Host ("编译成功：build\快速访问.exe（{0} 个源文件，{1:N0} 字节）" -f $files.Count, (Get-Item 'build\快速访问.exe').Length) -ForegroundColor Green
exit (Run-SelfTest)
