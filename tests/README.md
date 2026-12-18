# 验证工具（Desktop Lyrics 1.11–1.13）

这里只保留测试**源码**；编译出的 `.exe`、截图和其他运行产物属于本地临时文件，不随仓库提交。
测试覆盖本 fork 的三组修补：置顶保持（1.11）、自动淡出（1.12）、暂停/停止自动隐藏（1.13）。

## 前置环境

- Windows 桌面会话、.NET Framework 4.x、C# 编译器 `csc.exe`（可用 `%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe`）。
- 真机脚本需要已安装 MusicBee 与已启用 Desktop Lyrics 插件；MusicBee 默认路径为 `C:\Program Files (x86)\MusicBee\MusicBee.exe`。
- 真机脚本请用 **64 位 PowerShell**；离线 WinForms 探针按 **x86** 编译，与 MusicBee 一致。

## PauseHideTest.cs — 离线状态机与设置绑定

覆盖暂停/停止隐藏、播放显示、过渡状态保持、关闭开关不显示隐藏、跨线程 `BeginInvoke`、设置面板复选框即时生效，共 26 项断言。

```powershell
csc -nologo -target:exe -platform:x86 -out:PauseHideTest.exe `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Core.dll PauseHideTest.cs
.\PauseHideTest.exe ..\patched\mb_DesktopLyrics-1.13.0.dll
```

需要交互式桌面（会短暂创建歌词窗口与设置窗口）。通过时输出 `RESULT : PASS (26/26 checks)`；本目录会生成 `settings-1.13.0.png`。

## FadeSettingsTest.cs — 离线自动淡出回归

验证旧配置默认值 10、真实淡出像素（有字 → 全透明 → 新句恢复）与设置行的数字控件。会创建置顶歌词窗口和黑色幕布并截图，运行期间不要运行其他置顶窗口，结束后会留下 `fade-1-before.png`、`fade-2-after.png`、`fade-3-revived.png`、`settings-1.12.0.png`。

```powershell
csc -nologo -target:exe -platform:x86 -out:FadeSettingsTest.exe `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll FadeSettingsTest.cs
.\FadeSettingsTest.exe ..\patched\mb_DesktopLyrics-1.13.0.dll
```

通过时输出 `RESULT : PASS`，文字像素约 `6877 → 0 → 4856`。

## pause-live-verify.ps1 — 真机暂停/停止端到端验证

**运行前必须完全关闭 MusicBee**。脚本会：

1. 在内存中备份 `desktopLyrics.json` 原始字节；
2. 启动 MusicBee，用自带命令行开关 `/PlayPause`、`/Stop` 驱动播放，读取真实 `Desktop Lyrics` 窗口的 `IsWindowVisible`；
3. 跑两轮：`AutoHide=true`（启动隐藏、播放显示、暂停隐藏、恢复显示、停止隐藏、再播显示），再跑 `AutoHide=false`（启动/播放/暂停/停止均可见）；
4. 在第一轮中间调用同目录的 `live-verify.ps1` 做置顶保持回归；
5. 关闭它启动的 MusicBee，并在 `finally` 中把 `desktopLyrics.json` 逐字节恢复为原样。

```powershell
# 在仓库根目录执行
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\pause-live-verify.ps1
```

通过时输出 `RESULT : PASS (13/13 checks)` 和 `original desktopLyrics.json restored exactly: True`。脚本会生成 `pause-live-1.13.0-paused.png`、`pause-live-1.13.0-resumed.png`、`pause-live-1.13.0-playing.png`、`autohide-off-paused.png`、`autohide-off-stopped.png` 作为本地证据（未提交）。
脚本会真实播放当前曲目、修改并恢复 `%APPDATA%\MusicBee\desktopLyrics.json`；不确定时先用离线 `PauseHideTest.cs`。

## live-verify.ps1 — 真机置顶保持回归

要求 MusicBee 正在播放、歌词窗口可见。它把歌词窗口人为降级为非置顶并用普通窗口压住，等待最多 5 秒看插件是否自动夺回 `WS_EX_TOPMOST`。`pause-live-verify.ps1` 会自动在播放阶段调用它；也可单独运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\live-verify.ps1
```

通过时输出 `RESULT : PASS - plugin promoted ...`；找不到歌词窗口时退出码 2。

## TopmostProbe.cs — 离线置顶 A/B 探针

反射加载指定 DLL，离线比对“只置顶一次的上游版本”与“带保持置顶修补的版本”。32 位进程可验证 MusicBee 实际使用的 x86 行为。

```powershell
csc -nologo -target:exe -platform:x86 -out:TopmostProbe32.exe `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll TopmostProbe.cs
.\TopmostProbe32.exe ..\patched\mb_DesktopLyrics-1.13.0.dll
```

脚本退出码 `0` 表示被遮挡后自行恢复，`1` 表示仍被压住。旧版 `TopmostProbe.exe` 为 64 位构建。
