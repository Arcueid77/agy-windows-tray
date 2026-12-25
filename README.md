# Antigravity Windows Tray

[下载 Windows x64 版](https://github.com/Arcueid77/agy-windows-tray/releases/latest) · [English](#english) · [v2.0.1 更新记录](releases/v2.0.1.md)

把 Antigravity 原窗口收进系统托盘，返回时无需重新加载页面。单击托盘图标恢复窗口，右键可选择项目或查看任务状态。任务本身的运行与保留由客户端负责。

适用于 Windows 10 22H2 / Windows 11 x64 和 .NET Framework 4.8。直接运行 EXE 即可使用窗口功能。完整模式需要客户端能启动 Node.js Sidecar，建议使用 Node.js 24。任务状态依赖兼容的 [Agy Powertools](https://github.com/WhiteBr1ck/agy-powertools) 本机接口。

## 安装与升级

下载 Release 中的 Windows ZIP 并解压。在包含 `AgyWindowsTray.exe` 的目录里选择对应命令。助手不会自动更新。

```powershell
# 首次安装
.\manage.ps1 -Action Install

# 已安装 v1.0、v1.1 或 v2.x 时，从新包目录升级
.\manage.ps1 -Action Upgrade
```

安装位置为 `%USERPROFILE%\.gemini\config\plugins\agy-powertools-mods-windows-tray\`。升级前先恢复旧窗口，保留偏好设置和用户额外文件。安装或升级后，请在工作保存好时重启一次 Antigravity。若文件被占用，退出客户端后重试。

只需要最小化到托盘时，可直接运行 `AgyWindowsTray.exe --lightweight`，或在托盘设置中切换轻量模式。客户端自带的 **Run in background** 可能产生另一个托盘图标，可按需在客户端设置中关闭。

## 使用

- 默认在最小化、点击关闭按钮和按 Alt+F4 时隐藏。三个行为可分别开关。助手启动前已最小化的窗口不会被自动接管。
- 单击默认恢复全部隐藏窗口，可改为只恢复最近隐藏的窗口。右键可以选择单个窗口、恢复全部、手动隐藏全部。
- 可选 **Ctrl+Alt+A** 唤醒、启动时隐藏、仅在任务进行时自动隐藏、任务状态通知和免打扰。快捷键默认关闭，注册冲突会提示。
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
| Sidecar | 读取 DevToolsActivePort 或环境指定的端口文件。仅连接 127.0.0.1 调试端口，通过 CDP 读取本机客户端页面状态并临时监听自绘关闭按钮。子进程管道传递窗口标题、状态和操作编号，不传递对话正文。启动助手前移除 AGY_* 和 ANTIGRAVITY_* 环境变量。 |
| 轻量模式 | 关闭键鼠钩子和 CDP，保留窗口事件、最小化、手动恢复及可选快捷键。 |
| 持久化 | 仅向 `%USERPROFILE%\.gemini\antigravity\plugin_data\agy-powertools-mods-windows-tray\` 写入 `settings.json`、会话恢复记录 `recovery-*.json` 及临时文件。不保存窗口标题或对话内容。 |

不访问外部网络，不读取凭据库，不修改 Antigravity 安装文件、`app.asar` 或 Powertools。无 MCP 或登录启动项。CDP 和任务状态的可用性随客户端版本变化。

## 构建与验证

```powershell
.\scripts\build.ps1
.\scripts\test.ps1
```

Windows 自带 Framework64 C# 编译器生成 ZIP 和 SHA-256 至 `dist\`。测试需要 Node.js 24。完整测试还需要 Python 3.8+ 和运行 Explorer 的交互式 Windows 会话。

`-Headless` 运行独立 Win32 桌面的延迟恢复、设置和打包 Sidecar 测试。完整测试还会启动隔离配置及测试窗口，使用真实 Win32 托盘和子进程管道，自绘按钮与任务信号由模拟 CDP 提供。CI 对 main、PR 和版本标签构建并测试。与清单版本匹配的发布标签通过检查后会发布 ZIP 和校验文件。

## English

Windows 10 22H2 / 11 x64 with .NET Framework 4.8. Extract the [latest Windows ZIP](https://github.com/Arcueid77/agy-windows-tray/releases/latest). Run the EXE for standalone window management or use `.\manage.ps1 -Action Install` to install beside Powertools. For upgrades run `.\manage.ps1 -Action Upgrade` from the new ZIP. Restart Antigravity when ready. Run `.\manage.ps1 -Action Uninstall` in the installed folder to restore windows and remove the companion.

- Minimize, close and Alt+F4 have separate switches. Left-click restores all or the most recently hidden window. Right-click to select a window, hide all, configure Ctrl+Alt+A, hide at startup, check diagnostics or restart the helper.
- Blue means active, yellow needs input, green means unread results and red signals an error. Click a task notification to return to the matched window. Task status needs compatible Powertools APIs and the Node.js Sidecar (Node 24 recommended). Without these signals the helper falls back to title counts and window controls. Task-only mode leaves native close behavior intact if activity is unknown.
- The standard-user helper verifies process and window identity. Optional low-level mouse and keyboard hooks handle close and Alt+F4. The Sidecar connects only to local CDP at 127.0.0.1 and temporarily listens for custom close clicks. Ambiguous or unavailable page matches may leave native close behavior in place. Lightweight mode disables CDP and input hooks.
- Settings and recovery records are under `~/.gemini/antigravity/plugin_data/agy-powertools-mods-windows-tray/`. No remote connections, automatic updates, credential access or client modifications. Use `AgyWindowsTray.exe --restore` after a forced stop. A nonzero exit code means recovery needs another attempt. Use the same `--home` when testing. Other options include `--antigravity-exe`, `--lightweight`, `--hide-on-minimize` and `--no-hide-on-minimize`.

Originated in [Agy Powertools PR #385](https://github.com/WhiteBr1ck/agy-powertools/pull/385). Thanks to [@lws123321](https://github.com/lws123321) for [configurable minimize behavior](https://github.com/Arcueid77/agy-windows-tray/pull/1). [MIT license](LICENSE).
