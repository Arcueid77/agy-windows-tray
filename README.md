# Antigravity Windows Tray

[下载 Windows x64 版](https://github.com/Arcueid77/agy-windows-tray/releases/latest) · [English](#english) · [v3.0 更新记录](releases/v3.0.md)

把 Antigravity 原窗口收进系统托盘，返回时无需重新加载页面。单击打开快捷面板，双击恢复全部，右键打开传统菜单。任务本身的运行与保留由客户端负责。

适用于 Windows 10 22H2 / Windows 11 x64 和 .NET Framework 4.8。直接运行 EXE 即可使用窗口功能。完整模式需要客户端能启动 Node.js Sidecar，建议使用 Node.js 24。任务状态依赖兼容的 [Agy Powertools](https://github.com/WhiteBr1ck/agy-powertools) 本机接口。

## 安装与升级

下载 Release 中的 Windows ZIP 并解压。在包含 `AgyWindowsTray.exe` 的目录里选择对应命令。助手不会自动更新。

```powershell
# 首次安装
.\manage.ps1 -Action Install

# 已安装旧版本时，从新包目录升级
.\manage.ps1 -Action Upgrade
```

安装位置为 `%USERPROFILE%\.gemini\config\plugins\agy-powertools-mods-windows-tray\`。升级前先恢复旧窗口，保留偏好设置和用户额外文件。安装或升级后，请在工作保存好时重启一次 Antigravity。若文件被占用，退出客户端后重试。

只需要最小化到托盘时，可直接运行 `AgyWindowsTray.exe --lightweight`，或在托盘设置中切换轻量模式。客户端自带的 **Run in background** 可能产生另一个托盘图标，可按需在客户端设置中关闭。

## 使用

| 操作 | 效果 |
| --- | --- |
| 单击托盘图标 | 打开快捷面板。助手会等系统双击判定时间结束，避免双击时面板闪现。 |
| 双击托盘图标 | 恢复全部隐藏窗口。没有隐藏窗口时尝试唤醒最近使用的窗口。 |
| 右键托盘图标 | 打开传统菜单，可直接选择窗口、打开面板、调整设置或查看诊断。 |
| 窗口列表 | 单击标题唤醒窗口。右侧眼睛图标表示可见，划线表示已隐藏。点击图标可切换该窗口的显示状态。 |
| 排序 | 默认“任务优先”，将异常、待确认和未读排在前面。点排序按钮可切换为“隐藏优先”。 |
| 快捷操作 | 顶部铃铛切换免打扰，右上角“…”打开设置、诊断和退出助手。面板底部可切换轻量模式、隐藏或恢复全部窗口。 |

面板打开时点搜索框或按 **Ctrl+K** 筛选窗口标题。上下键选择，Enter 唤醒。Esc 先退出搜索，再收起面板。点外部也可收起。搜索范围限于当前窗口标题，搜索词随面板关闭而清空。长列表支持滚轮、拖动滚动条、Home、End 和翻页键。

面板通过 Sidecar 跟随已匹配的 Antigravity 窗口主题，只接收背景、正文、主色、成功、警告、错误六个 RGB 值。缺少有效主题时沿用本次运行中最近的配色，首次打开则按 Windows 的应用明暗偏好选择。轻量模式关闭主题同步。

**从旧版升级** 已勾选“单击仅恢复最近隐藏的窗口”的用户会保留这个操作。可右键选择“打开快捷面板”，或在设置里取消“单击直接恢复最近窗口（跳过面板）”。双击始终恢复全部。

## 行为与设置

- 默认在最小化、点击关闭按钮和按 Alt+F4 时隐藏。三个行为可分别开关。助手启动前已最小化的窗口不会被自动接管。
- 右上角“…”可打开设置。可选 **Ctrl+Alt+A** 唤醒、启动时隐藏、仅在任务进行时自动隐藏、任务状态通知和免打扰。快捷键默认关闭，注册冲突会提示。免打扰保留托盘状态点。
- **仅在任务进行时自动隐藏** 依赖运行或等待信号。状态未知时保留客户端原有行为，包括正常关闭。轻量模式停用这项限制。
- **运行诊断** 显示窗口数量、已匹配的页面、快捷键和钩子状态。重启助手会先恢复已隐藏窗口。**退出助手并恢复窗口** 保留客户端。**退出 Antigravity** 向已验证的窗口发送正常关闭请求，客户端仍可询问是否保存。
- 同一 Windows 会话和配置目录只运行一个助手。命令行设置用于新实例，已有实例请通过托盘菜单调整。

| 托盘图标 | 含义 |
| --- | --- |
| 原始图标 | 空闲或只有窗口信息 |
| 蓝色脉动 | 任务进行中 |
| 黄色 | 等待用户操作 |
| 绿色 | 存在未读结果 |
| 红色 | 当前任务报告了错误 |

悬停显示隐藏窗口数、未读数与助手运行时间。多个窗口可能反映同一个账户的未读总数，因此取最大值。首次连接和切换页面只建立基线。后台状态变化可触发 Windows 通知，点击通知返回相关窗口。Windows 通知设置会影响提醒是否显示。

状态来自 Powertools 的运行列表、执行状态和未读计数。缺少接口时从窗口标题读取 `(N)`，没有可信信号时显示“仅窗口”。任务结束不代表执行成功。

**状态时长** 从助手首次观察到该窗口处于当前状态时开始计算。切换会话、状态变化或失去匹配后重新计时。每个窗口最多显示一行，时长不含助手连接前的时间。

**最低剩余额度** 只读取 Powertools 适配器可见的本机缓存。对同一份缓存中的有效额度池，按 5 小时和 7 天分别取最低剩余百分比。两个数可能来自不同额度池。没有可用缓存、读取失败、超过 5 分钟或轻量模式下会隐藏。助手不会请求刷新额度或读取账户凭据。

自绘关闭按钮需要 Sidecar，单独运行 EXE 不提供页面桥接。助手能识别以 `...` 或 `…` 截断的窗口标题。多个窗口的标题开头相同时，助手会结合先前的窗口关联和前台焦点判断。无法确认目标或桥接失效时，按钮可能按客户端默认方式关闭窗口。

## 恢复与卸载

助手被强制结束后，可以用同一份 EXE 运行以下命令。返回码 0 表示已恢复或记录已失效，非零时请保留记录并重试。

```powershell
$p = Start-Process .\AgyWindowsTray.exe -ArgumentList '--restore' -Wait -PassThru
$p.ExitCode
```

在安装目录执行 `.\manage.ps1 -Action Uninstall` 可恢复窗口并删除本插件的已知文件、设置及空目录。如有其他 Windows 会话的恢复记录，请先回到原会话执行恢复。便携副本可在恢复成功后删除。

可选参数包括 `--antigravity-exe "D:\Apps\Antigravity.exe"`、`--no-hide-on-minimize`、`--hide-on-minimize`、`--lightweight` 和 `--home "C:\Test Home"`。隔离测试时，启动和恢复要使用同一个 `--home`，管理脚本使用 `-HomeDirectory`。

## 运行范围

| 组件 | 读写和权限 |
| --- | --- |
| 助手 | 普通用户权限。读取程序路径、产品信息、图标、会话内窗口标题及位置。核验进程创建时间、PID、窗口线程和生命周期标记。WinEvent 监听窗口变化，通常每两秒复查一次，事件不可用时缩短间隔。 |
| 输入 | 关闭按钮和 Alt+F4 选项分别使用低级鼠标及键盘钩子，在独立线程仅拦截已识别目标的相关操作。不保存或上传键鼠输入。可选全局快捷键使用 RegisterHotKey。 |
| Sidecar | 读取 DevToolsActivePort 或环境指定的端口文件。仅连接 127.0.0.1 调试端口，通过 CDP 读取本机客户端页面状态并临时监听自绘关闭按钮。子进程管道传递窗口标题、状态、未读数、六个主题色、额度百分比和缓存时间、操作编号，不传递对话正文或账户标识。启动助手前移除 AGY_* 和 ANTIGRAVITY_* 环境变量。 |
| 轻量模式 | 关闭键鼠钩子和 CDP，保留窗口事件、最小化、手动恢复及可选快捷键。 |
| 持久化 | 仅向 `%USERPROFILE%\.gemini\antigravity\plugin_data\agy-powertools-mods-windows-tray\` 写入 `settings.json`、会话恢复记录 `recovery-*.json` 及临时文件。不保存窗口标题或对话内容。 |

不访问外部网络，不读取凭据库，不修改 Antigravity 安装文件、`app.asar` 或 Powertools。无 MCP 或登录启动项。CDP 和任务状态的可用性随客户端版本变化。

## 构建与验证

```powershell
.\scripts\build.ps1
.\scripts\test.ps1
```

Windows 自带 Framework64 C# 编译器生成 ZIP 和 SHA-256 至 `dist\`。测试需要 Node.js 24。完整测试还需要 Python 3.8+ 和运行 Explorer 的交互式 Windows 会话。

`-Headless` 在隔离的 Win32 桌面测试面板、窗口恢复和设置，并运行打包后的 Sidecar 测试。添加 `-PreviewDirectory .\dist\preview -PreviewCulture zh-CN` 可用示例数据渲染面板，英文使用 `en-US`。完整测试还会启动隔离配置及测试窗口，使用真实 Win32 托盘和子进程管道，自绘按钮与任务信号由模拟 CDP 提供。CI 对 main、PR 和版本标签构建并测试。与清单版本匹配的发布标签通过检查后会发布 ZIP 和校验文件。

## English

Windows 10 22H2 / 11 x64 with .NET Framework 4.8. Extract the [latest Windows ZIP](https://github.com/Arcueid77/agy-windows-tray/releases/latest). Run the EXE for standalone window management or use `.\manage.ps1 -Action Install` to install beside Powertools. For upgrades run `.\manage.ps1 -Action Upgrade` from the new ZIP. Restart Antigravity when ready. Run `.\manage.ps1 -Action Uninstall` in the installed folder to restore windows and remove the companion.

- Click the tray icon to open the panel. Double-click to restore all. Right-click for the classic menu, settings, diagnostics and restart. If you previously enabled single-click restore of the most recent window, that preference stays in effect. Choose **Open panel** in the menu or turn off the preference to open the panel by default.
- Click a row to focus or restore a window, or use the eye icon to hide or show it. Switch between task priority and hidden windows first. Times measure how long the helper has observed the current state of each matched window.
- Press **Ctrl+K** in the panel to filter current window titles. Use the arrow keys and Enter to navigate. Esc clears the filter, then closes the panel. Search text is discarded on dismissal. The Sidecar reads six RGB values from matched windows to follow the app theme.
- When available, the panel shows the lowest remaining percentage across valid pools for each period (5h and 7d) in one local cache sample less than five minutes old. The helper never requests a quota refresh. Lightweight mode disables this display. The switches and gear use your saved preferences.
- Minimize, close and Alt+F4 have separate switches. The optional Ctrl+Alt+A shortcut and hide-at-startup behavior are available in Settings. Exiting the helper restores hidden windows and leaves Antigravity running.
- Blue means active, yellow needs input, green means unread results and red signals an error. Click a task notification to return to the matched window. Task status needs compatible Powertools APIs and the Node.js Sidecar (Node 24 recommended). Without these signals the helper falls back to title counts and window controls. Task-only mode leaves native close behavior intact if activity is unknown.
- The standard-user helper verifies process and window identity. Optional low-level mouse and keyboard hooks handle close and Alt+F4. The Sidecar connects only to local CDP at 127.0.0.1 and temporarily listens for custom close clicks. Ambiguous or unavailable page matches may leave native close behavior in place. Lightweight mode disables CDP and input hooks.
- Settings and recovery records are under `~/.gemini/antigravity/plugin_data/agy-powertools-mods-windows-tray/`. No remote connections, automatic updates, credential access or client modifications. Use `AgyWindowsTray.exe --restore` after a forced stop. A nonzero exit code means recovery needs another attempt. Use the same `--home` when testing. Other options include `--antigravity-exe`, `--lightweight`, `--hide-on-minimize` and `--no-hide-on-minimize`.

Originated in [Agy Powertools PR #385](https://github.com/WhiteBr1ck/agy-powertools/pull/385). Thanks to [@lws123321](https://github.com/lws123321) for [configurable minimize behavior](https://github.com/Arcueid77/agy-windows-tray/pull/1). [MIT license](LICENSE).
