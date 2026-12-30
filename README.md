# Antigravity Windows Tray

[功能演示与安装指南](https://arcueid77.github.io/agy-windows-tray/?lang=zh) · [下载 Windows x64 版](https://github.com/Arcueid77/agy-windows-tray/releases/latest) · [English](#english) · [v3.2 更新记录](releases/v3.2.md)

把 Antigravity 原窗口收进系统托盘，返回时无需重新加载页面。**右键打开快捷面板，左键默认唤醒窗口**。有兼容的 Powertools 和 Sidecar 时，面板直接列出近期与活跃会话。任务的运行与保留由客户端负责。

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

快捷面板和设置页使用 Windows 自带的 DirectWrite 绘制文字。DirectWrite 不可用时自动使用 GDI+，无需安装额外组件。

| 操作 | 效果 |
| --- | --- |
| 左键单击托盘图标 | 默认唤醒全部隐藏窗口，无隐藏窗口时尝试激活最近使用的窗口。可在设置中改为打开面板。 |
| 双击托盘图标 | 始终恢复全部隐藏窗口。 |
| 右键托盘图标 | 始终打开快捷面板。铃铛切换免打扰，齿轮打开设置，⋯ 提供诊断、重启助手、退出助手并恢复窗口、退出 Antigravity。 |
| 会话与窗口 | 点击会话先唤醒对应窗口。页面路由可用时切到该会话，标有“仅唤醒窗口”时只展示状态。多窗口时可悬停行尾眼睛查看并执行隐藏或恢复。 |
| 排序 | 默认按异常、等待确认、未读、运行中、最近结束、空闲排序。可切换到各窗口内的“最近优先”。只有窗口列表时可切换为“隐藏优先”。 |
| 底栏 | 左侧直接退出 Antigravity。右侧在有隐藏窗口时显示蓝色恢复按钮，否则显示隐藏按钮。操作始终针对窗口。 |

每个匹配的页面最多列出 12 个未归档会话，优先保留有任务状态的会话。同一目录在不同窗口中会分别标出窗口编号。没有会话目录或页面匹配时保留窗口操作，单窗口自动收起搜索和排序，显示状态卡片。轻量模式可在齿轮页开启，顶栏显示“轻量已开启”。

点击搜索框或按 **Ctrl+K** 筛选当前列表中的标题。上下键选择，Enter 打开，Esc 先退出搜索，再收起面板。点外部也可收起，搜索词随面板关闭清空。长列表和小屏设置页都支持滚轮、拖动滚动条、Home、End、PageUp 和 PageDown。

面板通过 Sidecar 跟随已匹配的 Antigravity 窗口主题，只接收背景、正文、主色、成功、警告、错误六个 RGB 值。缺少有效主题时沿用本次运行中最近的配色，首次打开则按 Windows 的应用明暗偏好选择。轻量模式关闭主题同步。

**从旧版升级** 会保留“左键仅恢复最近隐藏窗口”的偏好。设置页的“左键单击托盘图标”可在“唤醒”和“面板”之间切换，双击仍恢复全部窗口。

## 行为与设置

- 默认在最小化、点击关闭按钮和按 Alt+F4 时隐藏。三个行为可分别开关。助手启动前已最小化的窗口不会被自动接管。
- 右键托盘图标，点右上角齿轮，可设置 **Ctrl+Alt+A** 唤醒、启动时隐藏、仅在任务进行时自动隐藏、任务状态通知、免打扰和轻量模式。快捷键默认关闭，注册冲突会提示。免打扰保留托盘状态点。设置更改即时保存，点左上角箭头或按 Esc 返回。
- **仅在任务进行时自动隐藏** 依赖运行或等待信号。状态未知时保留客户端原有行为，包括正常关闭。轻量模式停用这项限制。
- 设置页底部提供 **恢复最近窗口** 和 **运行诊断**。诊断显示窗口数量、已匹配的页面、快捷键和钩子状态。重启助手会先恢复已隐藏窗口。**退出助手并恢复窗口** 保留客户端。
- **退出 Antigravity** 在底栏、⋯ 和设置页都直接生效，托盘不再二次确认。助手先恢复隐藏窗口，恢复失败即取消退出。成功后仅向已验证的窗口发送正常关闭请求 `WM_CLOSE`，客户端仍可询问是否保存。
- 同一 Windows 会话和配置目录只运行一个助手。命令行设置用于新实例，已有实例请通过面板右上角的齿轮调整。

| 托盘图标 | 含义 |
| --- | --- |
| 原始图标 | 空闲或只有窗口信息 |
| 蓝色脉动 | 任务进行中 |
| 黄色 | 等待用户操作 |
| 绿色 | 存在未读结果 |
| 红色 | 当前任务报告了错误 |

悬停显示隐藏窗口数、未读数与助手运行时间。多个窗口可能反映同一个账户的未读总数，因此取最大值。首次连接和切换页面只建立基线。后台状态变化可触发 Windows 通知，点击通知返回相关窗口。Windows 通知设置会影响提醒是否显示。

会话标题和最近顺序来自 Powertools 的 `conversationDirectory().byId`。运行列表、执行状态和未读列表提供状态信号。点击可跳转的会话时，页面内使用 `router().navigate()`。页面失效、路由不可用或临时操作编号过期时只唤醒窗口。缺少状态接口时从窗口标题读取 `(N)`，无可信信号时只显示窗口信息。

**状态时长** 从首次观察到当前状态时开始计算，不含连接前的时间。只有在连续采样中观察到任务从运行或等待变为空闲才标为“已结束”，最长显示 5 分钟。这个标记不表示执行成功。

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
| Sidecar | 读取 DevToolsActivePort 或环境指定的端口文件。仅连接 127.0.0.1 调试端口，通过 CDP 读取页面状态并临时监听自绘关闭按钮。每条管道消息最多 4096 个 UTF-16 代码单元。只传窗口标题（最多 511）、会话标题摘要（每条最多 72）、状态、观测时长、未读数、六个 RGB 主题色、有效额度百分比及缓存时间、必要的操作编号。会话与项目 ID 留在页面内，不传递对话正文、账户 ID 或凭据。启动助手前移除 AGY_* 和 ANTIGRAVITY_* 环境变量。 |
| 轻量模式 | 关闭键鼠钩子和 CDP，保留窗口事件、最小化、手动恢复及可选快捷键。 |
| 持久化 | 仅向 `%USERPROFILE%\.gemini\antigravity\plugin_data\agy-powertools-mods-windows-tray\` 写入 `settings.json`、会话恢复记录 `recovery-*.json` 及临时文件。不保存窗口或会话标题、搜索词或对话内容。 |

不访问外部网络，不读取凭据库，不修改 Antigravity 安装文件、`app.asar` 或 Powertools。无 MCP 或登录启动项。CDP 和任务状态的可用性随客户端版本变化。

## 构建与验证

```powershell
.\scripts\build.ps1
.\scripts\test.ps1 -Headless -PreviewDirectory .\dist\preview -PreviewCulture zh-CN
.\scripts\test.ps1
```

Windows 自带 Framework64 C# 编译器生成 ZIP 和 SHA-256 至 `dist\`。测试需要 Node.js 24。完整测试还需要 Python 3.8+ 和运行 Explorer 的交互式 Windows 会话。

`-Headless` 在隔离的 Win32 桌面测试面板、窗口恢复和设置，并运行打包后的 Sidecar 测试。添加 `-PreviewDirectory .\dist\preview -PreviewCulture zh-CN` 可用示例数据渲染面板，英文使用 `en-US`。完整测试还会启动隔离配置及测试窗口，使用真实 Win32 托盘和子进程管道，自绘按钮与任务信号由模拟 CDP 提供。CI 对 main、PR 和版本标签构建并测试。与清单版本匹配的发布标签通过检查后会发布 ZIP 和校验文件。

## English

[Feature tour and installation guide](https://arcueid77.github.io/agy-windows-tray/?lang=en)

Windows 10 22H2 / 11 x64 with .NET Framework 4.8. Extract the [latest Windows ZIP](https://github.com/Arcueid77/agy-windows-tray/releases/latest). Run the EXE for standalone window management or use `.\manage.ps1 -Action Install` to install beside Powertools. For upgrades run `.\manage.ps1 -Action Upgrade` from the new ZIP. Restart Antigravity when ready. Run `.\manage.ps1 -Action Uninstall` in the installed folder to restore windows and remove the companion.

- Left-click to wake Antigravity by default. This restores hidden windows or activates a recent window. Settings can change the single click to open the panel or restore just the most recently hidden window. Double-click always restores all.
- Right-click for the panel. Use the gear for settings and lightweight mode. The ⋯ menu provides diagnostics, restart and both exit actions. **Quit Antigravity** in the footer, menu or settings restores hidden windows and sends `WM_CLOSE` to verified windows immediately, without a tray confirmation. If recovery fails, quitting is cancelled. The client can still ask about unsaved changes.
- The panel and settings use Windows DirectWrite for sharper text at the original font sizes. GDI+ is used automatically if DirectWrite is unavailable. No additional installation is required.
- Each matched page with a compatible Powertools directory shows up to 12 recent or active sessions. Switch between task priority and recency. Times start when a state is observed. Ended marks a transition to idle within the last five minutes. Click to wake the window and open the session. Rows marked “Wake only” have no available route.
- Press **Ctrl+K** to filter displayed titles. Use arrows and Enter to open a result. Esc clears search, then dismisses the panel. A single window without sessions uses a compact card. With multiple windows, use the eye to show or hide one. The footer offers restore only when windows are hidden. The list and settings support the mouse wheel, Home, End, Page Up and Page Down.
- When available, the panel shows the lowest remaining percentage across valid pools for each period (5h and 7d) in one local cache sample less than five minutes old. The helper never requests a quota refresh. Lightweight mode disables this display. The switches and gear use your saved preferences.
- Minimize, close and Alt+F4 have separate switches. The optional Ctrl+Alt+A shortcut and hide-at-startup behavior are available in Settings. Exiting the helper restores hidden windows and leaves Antigravity running.
- Blue means active, yellow needs input, green means unread results and red signals an error. Click a task notification to return to the matched window. Task status needs compatible Powertools APIs and the Node.js Sidecar (Node 24 recommended). Without these signals the helper falls back to title counts and window controls. Task-only mode leaves native close behavior intact if activity is unknown.
- The standard-user helper verifies process and window identity. Optional low-level mouse and keyboard hooks handle close and Alt+F4. The Sidecar connects only to local CDP at 127.0.0.1 and temporarily listens for custom close clicks. The pipes carry bounded titles, observed state, elapsed time, unread counts, six RGB colors, cached quota percentages with freshness information and short-lived operation handles. Session and project IDs stay in the page. No conversation bodies or account identifiers cross the pipes. Lightweight mode disables CDP and input hooks.
- Settings and recovery records are under `~/.gemini/antigravity/plugin_data/agy-powertools-mods-windows-tray/`. No remote connections, automatic updates, credential access or client modifications. Use `AgyWindowsTray.exe --restore` after a forced stop. A nonzero exit code means recovery needs another attempt. Use the same `--home` when testing. Other options include `--antigravity-exe`, `--lightweight`, `--hide-on-minimize` and `--no-hide-on-minimize`.

Originated in [Agy Powertools PR #385](https://github.com/WhiteBr1ck/agy-powertools/pull/385). Thanks to [@lws123321](https://github.com/lws123321) for [configurable minimize behavior](https://github.com/Arcueid77/agy-windows-tray/pull/1). [MIT license](LICENSE).
