# MusicBee 桌面歌词修复包（Desktop Lyrics 1.13.0）

> 仓库内位置：本文件在 `patched/`（发布说明、脚本、补丁与 DLL）；源码在仓库根目录；测试源码在 `../tests/`。


针对插件 **Desktop Lyrics**（`mb_DesktopLyrics.dll`，作者 Charlie Jiang，上游仓库 `cqjjjzr/MusicBee-DesktopLyrics`）。
本目录是自编译的修补版：**歌词窗口被其它窗口压下去后会自己夺回最上层**；一句显示过久会自动淡出；
**勾选隐藏开关后，暂停或停止播放会自动隐藏歌词，恢复播放后重新显示**。

---

## 1. 根因（已实测复现，不是猜的）

插件在 `FrmLyrics_Load` 里只置顶 **一次**（`TopMost = true` + `SetWindowPos(HWND_TOPMOST)`），
之后 **没有任何代码再重申**（100 ms 的 `TimerTick` 只更新文字、用 `UpdateLayeredWindow` 重绘，不碰 Z 序）。

于是：

* 歌词窗口刚创建时在最上层 → **刚开 MusicBee 时看起来正常**；
* 一旦有任何别的窗口被激活/参与 Z 序竞争，歌词被挤出置顶层，**就永远回不去了** → 切一次窗口就被 DSH、浏览器、游戏、Office 压住。

离线 A/B 实测（同一段探针，只换取 DLL）：

| 构建 | 被压后 2.6 秒 |
|---|---|
| 上游 1.10.0 | `topmost=False recovered=False` → **仍然被压住** |
| 本包 1.11.0 | `topmost=True recovered=True` → **夺回最上层** |

（探针源码在 `../tests/TopmostProbe.cs`，可随时复跑；32/64 位都验过，MusicBee 是 x86。）

## 2. 1.11.0 改了什么（源码见仓库根目录，diff 见 `0001-topmost-and-autoclear.patch`）

1. **`FrmLyrics.cs`** — 加一个 1 秒的 UI 定时器：沿 Z 序向上找，只要上方存在"**可见 + 与歌词区域重叠**"的窗口，就重申一次置顶。
   * 不是只看紧邻那层（那层常是 0×0 的输入法/工具栏隐藏窗，会导致永远判成"没人压着"）；
   * 没人压着时**零调用**，不会和任务栏、输入法候选框等系统置顶窗抢位置；
   * 窗体销毁时定时器一并清掉。注意：插件菜单关歌词走的是 `Dispose()`，而 `Form.Dispose()` **不会**触发 `FormClosed`（已实测），所以两个事件都挂了 `StopKeepTopTimer()`；
2. **`UnmanagedHelper.cs`** — 新增不抛异常的 `TrySetTopMost`，标志位补 `SWP_NOACTIVATE | SWP_NOOWNERZORDER`（只调 Z 序，不移动/不缩放/不抢焦点，不干扰 `UpdateLayeredWindow` 画的歌词位图）。
3. **`Properties/AssemblyInfo.cs`** — 版本 `1.10.1.0` → **`1.11.0.0`**，用来在 MusicBee 插件页一眼确认跑的是这一份。
4. **`DesktopLyrics.csproj`** — 改写成 SDK-style，使 `dotnet build` 可编译（上游那份是半迁移状态：`<PackageReference>` 与指向 `packages\` 的死 `HintPath` 并存，且 Release 的 `AfterBuild` 用到了从未导入的 `Zip` 任务）。行为不变：同程序集名、同根命名空间、同内嵌资源、AnyCPU。
   Costura 仍把 `Newtonsoft.Json` / `Cyotek.Windows.Forms.ColorPicker` **嵌进单文件 DLL**，MusicBee 目录里依旧只有一个 dll。

## 2.5 验证记录（2026-11-03 实测）

| 测试 | 对象 | 结果 |
|---|---|---|
| 离线探针 ×2（64 位） | 上游 1.10.0 | 被压后 2.6 s 仍未恢复 → **FAIL（复现 bug）** |
| 离线探针 ×2（64 位） | 本包 1.11.0 | 被压后 1 s 内夺回 → **PASS** |
| 离线探针（32 位，对齐 MusicBee 的 x86） | 上游 / 本包 | FAIL / **PASS** |
| 真机 `live-verify.ps1` ×2 | 已装的 1.11.0 + 运行中的 MusicBee | 降级 + 普通窗口压上去 → **442 ms / 451 ms 自行夺回（PASS）** |
| 真机 `live-verify.ps1` ×2（最终版，含 `Dispose` 清理） | 重新安装后同上 | **393 ms / 498 ms 自行夺回（PASS）** |
| CPU 开销（20 s 采样） | MusicBee | **0.16%**，内存无增长 |

真机复跑命令（需 64 位 PowerShell；32 位进程会被 UIPI 拒绝跨进程改窗口状态）：

```powershell
powershell -ExecutionPolicy Bypass -File ..\tests\live-verify.ps1
```

## 3. 安装 / 回滚

```powershell
# 先完全退出 MusicBee（含托盘图标），然后：
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

脚本会把原版备份成 `%APPDATA%\MusicBee\Plugins\mb_DesktopLyrics.dll.bak-upstream`，
覆盖后再读回文件版本校验必须是 `1.13.0.0`。

```powershell
# 任何时候一行回滚（同样要先退出 MusicBee）：
powershell -ExecutionPolicy Bypass -File .\rollback.ps1
```

> 设置文件 `%APPDATA%\MusicBee\desktopLyrics.json` 的格式**没有改动**，字号/颜色/位置等设置原样保留。

## 4. 验收清单

1. 首选项 → 插件：显示 **Desktop Lyrics 1.13**。
2. 歌词正常显示，字号/颜色/位置不变。
3. **核心用例**：让 DSH / 浏览器 / 资源管理器窗口压到底部 → 歌词仍在最上面。
4. 最小化再还原 MusicBee、停止播放、切歌、标记无歌词 → 无异常、无残留。
5. 首选项里打开插件设置面板（用到内嵌的 Cyotek 取色器）→ 能开能存。
6. 拖动歌词改位置 → 仍可用。
7. 菜单 View → Desktop Lyrics 关/开 → 不崩（走 `Dispose` + 重建，验证定时器清理干净）。
8. 设置面板勾选 **Hide lyrics when paused or stopped** → 暂停即隐藏、继续播放即出现；取消勾选 → 暂停/停止都不隐藏。详见第 9 节。

任何一条不过：`rollback.ps1` 回原版，然后把现象告诉我。

## 5. 边界（重要）

* **独占全屏（exclusive fullscreen）游戏永远盖不住**：游戏绕过 DWM 合成，任何窗口（哪怕真·置顶）都上不去。想边玩边看歌词，游戏里改「无边框窗口化」，或保留 Windows 默认的「全屏优化」。CS2 默认全屏大概率仍看不到，属于预期，不是本补丁失效。
* **反作弊面无变化**：产物只是被 `MusicBee.exe` 加载的托管 DLL，只调 `user32!SetWindowPos` 等窗口 API 操作**自己的**窗口，稳态每秒最多 1 次；不含驱动、注入、D3D hook、输入模拟、跨进程内存读写。VAC（CS2）/ EAC（战雷）的威胁模型都不覆盖这种外部窗口置顶行为。自编译未签名二进制**可能触发一次 SmartScreen 提示**，与反作弊无关。
* **会被插件升级覆盖**：以后若用官方新版本覆盖这个 dll，本修复失效，需要重新打补丁重编。
* **会和别的"置顶窗口"抢**：如果你刻意让某个窗口（PiP、监控浮窗）压住歌词条，它会每秒把歌词顶回来。这是设计意图。
* 只动插件，不动 mp3/ID3、不动任何 `.lrc`。

## 6. 重新编译

```powershell
# 机器上已装 .NET SDK 8（本机 8.0.427）
cd ..   # 仓库根目录（源码就在根目录）
dotnet build DesktopLyrics.csproj -c Release
# 产物：bin\Release\net472\mb_DesktopLyrics.dll（Costura 已把依赖嵌入，单文件可用）
```

源码是从上游 `master`（commit `01f9780`，即 1.10.1）克隆后打的补丁，工作区里可用 `git diff` 复核每一行改动。

## 7. 排错

* **插件页版本不是 1.13** → 装错位置/没重启 MusicBee。
* **歌词不显示** → 先 `rollback.ps1` 确认是不是本补丁引起；再检查首选项里歌词源与 `desktopLyrics.json`。
* **偶尔 1 秒内被压住再跳上来** → 正常：重申周期是 1 秒。
* 想看内部行为：编译并运行 `../tests/TopmostProbe.cs` 的离线探针（见 `../tests/README.md`），输出会给出 `topmost` / z 序 / 是否夺回。

---

## 8. 1.12.0 新增：一句话停留太久自动淡出

### 为什么会有这个功能
LRC 只有「这句什么时候开始」，没有「什么时候结束」。插件（以及所有 LRC 播放器）的规则是：
**一句显示到下一句的时间戳为止；超过最后一句的时间戳就一直显示最后一句。**
所以间奏很长、或者歌词文件末句离曲终很远时，同一行会挂几十秒。
本机实测：309 个 `.lrc` 里 **186 个**末句到曲终 > 20 秒，**184 个**存在单句停留 > 20 秒
（最长的 123 秒）。`DREAM SOLISTER - Movie Ver.` 末句停在 5:19.56、曲长 6:03.28 → 必然挂 43.7 秒。

### 行为
* 当前这句显示超过 **N 秒**（默认 **10 秒**，`0` = 关闭）→ 花约 **0.32 秒淡出**到全透明，保持空白，直到下一句出现。
* 计时用**播放进度**而不是墙钟：暂停不会继续累计，拖动进度条往回拉会让这一句重新出现。
* 判定「还是同一句」用的是 **文本 + 时间戳**：同一句歌词重复唱（比如副歌 "La La La"）会按新的一句重新显示，
  不再出现「上一遍的字一直挂着不动」。

### 在哪改
插件设置窗口最下面一行：`Fade out a line after [10] seconds (0 = never)`
（也直接对应 `%APPDATA%\MusicBee\desktopLyrics.json` 里的 `AutoClearSeconds`；
老配置文件没有这个键时按 10 处理，不会变成 0。）

### 已验证（本机实测）
| 检查 | 结果 |
|---|---|
| 版本 | 1.12.0.0 |
| 老配置缺键时默认值 | **10**（不是 0） |
| 淡出是否真的把像素抹掉 | 文字像素 6877 → 淡出后 **0** → 新一句回来 4856 |
| 设置窗口新增项 | 存在、值正确、不超出窗口（本地截图 `settings-1.12.0.png`，未随仓库提交） |
| 真机连续观察（阈值临时设 3 秒） | 0–6s 有歌词 → **7–14s 全空** → 15s 新一句出现 |
| 设置落盘 | 在设置窗口改值后 `desktopLyrics.json` 出现 `AutoClearSeconds`，插件按新值执行 |

### 边界
* 淡出**不会**改歌词文件，也不会改时间轴；它只是显示层的行为。
* 一段间奏里如果确实没有下一句，屏幕就是空白——这正是「唱完了就消失」的预期。
* 如果某首歌你就是想让最后一句挂到结束，把 N 设成 0 即可（回到上游原行为）。

---

## 9. 1.13.0 修复：暂停时也自动隐藏歌词（绑定原隐藏开关）

### 问题与根因
用户勾选 `Hide lyrics when stopped` 后，暂停播放不会隐藏桌面歌词。

这不是配置没保存，也不是 MusicBee 没发通知：MusicBee 的 `PlayState` 里 **`Paused = 6` 与 `Stopped = 7` 是两个独立状态**，
而上游 `DesktopLyrics.cs` 的 `UpdatePlayState` 只处理了 `Stopped` 和 `Playing`，`Paused` 落进空分支。
核对上游 HEAD（1.10.1 源码）和原版备份 DLL 后确认：**原版没有暂停时隐藏的功能**；本机 1.12.0 也继承了同一段逻辑。
修复前真机复现：`/PlayPause` 暂停后 `Desktop Lyrics` 窗口仍可见；再 `/Stop` 才隐藏。

同时补了两个相关边角：
* 设置面板里**暂停/停止过程中**切换开关原本不会即时生效，要等下一次播放状态变化；
* 启动 MusicBee（或从 View → Desktop Lyrics 重新打开）时原本只显示窗口，不按开关和当前播放状态同步。

### 现在的行为（1.13.0）
仍然使用原来的 `SettingsObj.AutoHide`（配置键 **`AutoHide` 未改名**，原设置文件无需迁移）。
设置面板里的那一行文案改为 `Hide lyrics when paused or stopped`。

| `AutoHide` | 播放状态 | 歌词窗口 |
|---|---|---|
| 勾选 | `Playing` | 显示 |
| 勾选 | `Paused` / `Stopped` | 隐藏 |
| 勾选 | `Loading` / `Undefined`（过渡/未定状态） | 保持当前可见性，不清空、不来回闪 |
| 取消 | 任意状态 | 显示（包括正在暂停/停止、或刚从隐藏状态关掉开关） |

补充约定：
* 在设置面板切换勾选，**当场**按当前播放状态应用（暂停时取消勾选立刻出现；勾选立刻隐藏），不用等下一次播放/暂停；
* 启动时若勾选了开关且当前为暂停/停止，不再先把歌词亮出来；从菜单重新打开同理；
* 只改变歌词**窗口可见性**，不暂停/停止播放，不改 mp3、ID3 或任何 `.lrc`。

### 改了哪些代码
* `DesktopLyrics.cs`
  * `UpdatePlayState`：`Paused` 与 `Stopped` 一起按 `AutoHide` 隐藏；`Playing` 显示；关开关时显示；过渡状态保持现状。
  * `SetLyricsVisible` + `InvokeRequired/BeginInvoke`：播放状态通知不在 UI 线程时，回到创建窗口的线程改 `Visible`（并吞掉关闭菜单造成的已销毁窗口竞态）。
  * `ApplySettings`：设置改动后先重绘，再调用 `UpdatePlayState`，让开关即时生效；`Configure` 的 `SettingsChanged` 改走这里。
  * `StartupForm`：建好窗体并更新歌词后，按当前 `Player_GetPlayState()` 同步一次可见性。
* `FrmSettings.Designer.cs`：复选框文案 `Hide lyrics when stopped` → `Hide lyrics when paused or stopped`。
* `FrmSettings.cs`：`SettingsObj.AutoHide` 注释同步；序列化字段/格式不变。
* `Properties/AssemblyInfo.cs`：`1.12.0.0` → `1.13.0.0`。
* `install.ps1`：指向 `mb_DesktopLyrics-1.13.0.dll`，安装后校验 `1.13.0.0`。旧版 `mb_DesktopLyrics-1.12.0.dll` 保留作历史对照。
* 补丁文件：`0002-pause-autohide.patch` 是 **1.12.0 → 1.13.0 的增量 diff**（已用干净的 1.12.0 源码验证逐字节应用一致）；
  `0001-topmost-and-autoclear.patch` 已重新生成为 **上游 HEAD → 1.13.0 的累计 diff**。

### 验证记录（2026-12-19 本机实测，最终安装版）
最终安装/产物 DLL：`mb_DesktopLyrics-1.13.0.dll`（437248 字节，SHA-256 `C9ABA2E9327D9A1F232B7C500348EC4608E0153C0E20E0219CEE9D47F6736115`，
与 `bin\Release\net472\mb_DesktopLyrics.dll`、`%APPDATA%\MusicBee\Plugins\mb_DesktopLyrics.dll` 三者一致）。

| 检查 | 结果 |
|---|---|
| 离线状态/线程/设置绑定 `PauseHideTest.exe` | **26/26 PASS**：暂停/停止隐藏、恢复显示、过渡状态保持、关闭开关不隐藏、跨线程通知、设置面板切换即时显示/隐藏、复选框文案与布局 |
| 真机 `pause-live-verify.ps1`（开关开） | **PASS**：空载启动且上次为停止时启动即隐藏；播放→显示；暂停→隐藏；恢复→显示；停止→隐藏；停止后再播→显示 |
| 真机 `pause-live-verify.ps1`（开关关） | **PASS**：启动、播放、暂停、停止各状态都保持可见 |
| 真机开关保持 + 暂停/恢复后置顶回归 `live-verify.ps1` | **PASS**：人为降级并遮挡后 **263–329 ms**（两次运行）夺回最上层（故障注入测试） |
| 自动淡出回归 `FadeSettingsTest.exe` | **PASS**：默认值 10、有字 6877 px → 淡出 0 px → 新句 4856 px、设置窗口数字控件可见 |
| 设置文件与现场 | 测试前后逐字节一致（SHA-256 `61E973DEA90DA25C6D85635845E995614531A5ED0995D1069017BE8EFEB5F284`），`AutoHide=true`、`AutoClearSeconds=15` 等原值保留；MusicBee 已关闭，无残留进程 |

说明：真机脚本用 MusicBee 自带命令行开关 `/PlayPause`、`/Stop` 驱动播放，以真实 `Desktop Lyrics` 窗口的 `IsWindowVisible` 判定；
时间是在命令进程返回后的轮询（约 25 ms 间隔）中观察到的，不是音频帧级延迟。验证截图保存在本地工作区（未随仓库提交）：
`pause-live-1.13.0-paused.png`（暂停后无歌词）、`pause-live-1.13.0-resumed.png`（恢复后有歌词）、
`autohide-off-paused.png` / `autohide-off-stopped.png`（关开关仍显示）、`settings-1.13.0.png`（新文案）。

### 复跑验证
```powershell
# 先完全关闭 MusicBee；脚本会备份并在结束时逐字节恢复 desktopLyrics.json
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\pause-live-verify.ps1

# 纯离线状态/开关绑定测试（不需要启动 MusicBee）。
# 先按 tests/README.md 编译 tests\PauseHideTest.exe，然后：
.\tests\PauseHideTest.exe .\patched\mb_DesktopLyrics-1.13.0.dll
```
