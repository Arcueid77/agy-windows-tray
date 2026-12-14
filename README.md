# Antigravity Windows Tray

[中文](#中文) | [English](#english)

---

## 中文

适用于 Windows 10 22H2 / Windows 11 x64（基于系统自带 .NET Framework 4.8+）的 Antigravity 托盘助手：随客户端自动启动，支持最小化、标题栏关闭按钮（`×`）与 `Alt+F4` 隐藏原窗口到系统托盘并秒级恢复，无需重新初始化或重载页面；零外部网络请求、零凭据读取、不修改 `app.asar`。

### 功能特性

- **随客户端自启动**：通过 `sidecars/tray/` 随 Antigravity 启动自动拉起，客户端彻底退出时自动调用 `--restore` 清理恢复；也支持直接手动运行 `AgyWindowsTray.exe`。
- **完整托盘体验（保留原窗口、不重载）**：
  - 托盘显示从本地 `Antigravity.exe` 提取的应用图标；
  - 最小化、`×` 关闭按钮及 `Alt+F4` 均**隐藏**原窗口到托盘（支持多窗口，自动跳过 DevTools）；与 Antigravity 原生 `Run in background`（关闭时销毁窗口、重开需重建窗口并重新初始化前端）不同，本助手会直接恢复原窗口，打开即用且后台对话持续运行；
  - 左键单击 / 双击托盘图标恢复并置顶窗口；
  - 右键菜单支持 **打开 Antigravity**、**最小化时隐藏到托盘**（可勾选并持久化保存，取消勾选后最小化保留在任务栏，仅关闭与 `Alt+F4` 隐藏到托盘）、**退出托盘助手**（恢复窗口但保留客户端运行）与 **退出 Antigravity**（恢复并正常关闭客户端）。
- **异常恢复**：记录窗口身份与显示状态到 `recovery-*.json`，如助手意外中止，运行 `AgyWindowsTray.exe --restore` 即可安全恢复原窗口。

> **使用提示**：开启本插件时，建议在 Antigravity 设置中关闭原生的 **Run in background**，以避免任务栏托盘区出现重复图标；需要彻底退出客户端时，请右键托盘选择 **退出 Antigravity**。

### 安装与卸载

从 Release ZIP 解压后的目录运行：

```powershell
# 安装到 %USERPROFILE%\.gemini\config\plugins\agy-powertools-mods-windows-tray\
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\manage.ps1 -Action Install
```

安装后重启一次 Antigravity 即可自动生效。如需卸载，在已安装目录运行（会先自动恢复所有隐藏窗口再清理文件）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\manage.ps1 -Action Uninstall
```

> 常用可选参数：
> - `--restore`：恢复已隐藏窗口并退出运行中的助手（返回码 `0` 表示已完成或记录已失效）。
> - `--no-hide-on-minimize` / `--hide-on-minimize`：本次运行覆盖“最小化时隐藏到托盘”设置（仍拦截 `×` 与 `Alt+F4`）。
> - `--antigravity-exe "D:\Apps\Antigravity.exe"`：指定自定义安装路径（仍会校验产品名与进程路径）。
> - `--home "C:\Test Home"` / `-HomeDirectory`：用于隔离测试配置目录。

### 读写与权限范围

| 范围 | 行为 |
| --- | --- |
| Antigravity 程序文件 | 仅只读校验可执行文件路径、产品元数据与提取图标，不修改安装目录或 `app.asar`。 |
| 当前 Windows 会话 | 每 250 ms 读取顶层窗口状态，仅在托盘就绪时拦截已核验 Antigravity 窗口的 `×` 与 `Alt+F4`。 |
| Sidecar (`sidecars/tray/`) | 拉起 `AgyWindowsTray.exe` 前剥离 `ANTIGRAVITY_*` / `AGY_*` 环境变量，仅读取本机 `DevToolsActivePort` 并连接 `127.0.0.1` 页面拦截自绘关闭按钮。 |
| 独立状态目录 | 仅写入 `%USERPROFILE%\.gemini\antigravity\plugin_data\agy-powertools-mods-windows-tray\` 下的 `recovery-*.json`（恢复后自动清理）与可选的 `settings.json`（卸载时自动清理）。 |

### 构建与测试

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

构建脚本使用 Windows 自带的 Framework64 C# 编译器生成 x64 EXE，并将 ZIP 与 `.sha256` 输出到 `dist\`；测试脚本需要 Python 3.8+。

---

## English

A Windows 10 22H2 / Windows 11 x64 companion tray helper for Antigravity (built with the inbox .NET Framework 4.8+ compiler). Auto-starts with Antigravity and hides the original window to the system tray on minimize, close (`×`), or `Alt+F4`, restoring it instantly without reloading or re-initializing — with zero outbound network requests, zero credential access, and zero modifications to `app.asar`.

### Features

- **Auto-start with Antigravity**: Included `sidecars/tray/` launcher starts `AgyWindowsTray.exe` automatically when Antigravity opens and restores hidden windows on shutdown. Standalone manual launch is also supported.
- **Native-like Tray UX (Instant Restore, No Reload)**:
  - Uses the application icon extracted read-only from your local `Antigravity.exe`;
  - **Hides** verified Antigravity windows (multi-window aware, skipping DevTools) on minimize, titlebar close (`×`), or `Alt+F4`. Unlike Antigravity's built-in **Run in background** (which destroys the window on close and recreates/re-initializes the frontend on reopen), this helper preserves the original window so it reopens instantaneously while background conversations keep running;
  - Left-click / double-click the tray icon to restore and focus windows;
  - Right-click menu offers **Open Antigravity**, **Hide to tray on minimize** (persistent toggle — uncheck to keep minimized windows on the taskbar while still hiding on close/`Alt+F4`), **Exit tray helper** (restores windows while keeping Antigravity running), and **Quit Antigravity** (restores and closes Antigravity gracefully).
- **Crash Recovery**: Tracks verified window identities in `recovery-*.json`. Run `AgyWindowsTray.exe --restore` to recover hidden windows after a forced termination (exit code `0` confirms completion).

> **Tip**: When using this plugin, consider turning **off** Antigravity's built-in **Run in background** setting to avoid duplicate tray icons. Use **Quit Antigravity** from the tray menu whenever you want to exit the app completely.

### Install & Uninstall

Extract the release ZIP and run from the extracted folder:

```powershell
# Installs side-by-side into %USERPROFILE%\.gemini\config\plugins\agy-powertools-mods-windows-tray\
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\manage.ps1 -Action Install
```

Restart Antigravity once after installation so the `sidecars/tray/` launcher takes effect. To uninstall (automatically restores hidden windows first), run from the installed directory:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\manage.ps1 -Action Uninstall
```

> Optional flags:
> - `--restore`: Restore hidden windows and stop the running helper.
> - `--no-hide-on-minimize` / `--hide-on-minimize`: Override the minimize-to-tray behavior for the current run (close `×` and `Alt+F4` still hide to tray).
> - `--antigravity-exe "D:\Apps\Antigravity.exe"`: Target a custom Antigravity install path (product metadata is still verified).
> - `--home "C:\Test Home"` / `-HomeDirectory`: Use an isolated profile directory.

### Runtime Scope & Security

| Scope | Behavior |
| --- | --- |
| Antigravity binaries | Read-only verification of `Antigravity.exe` metadata and icon extraction. Never modifies installation files or `app.asar`. |
| Windows session | Polls window state every 250 ms; only hooks close (`×`) and `Alt+F4` for verified Antigravity desktop windows while the tray icon is active. |
| Sidecar (`sidecars/tray/`) | Scrubs `ANTIGRAVITY_*` / `AGY_*` env vars before spawning `AgyWindowsTray.exe`; reads local `DevToolsActivePort` and connects only to `127.0.0.1` pages to intercept custom-drawn close clicks. |
| Plugin state | Writes only `recovery-*.json` (cleaned up on restore) and optional `settings.json` (cleaned up on uninstall) under `%USERPROFILE%\.gemini\antigravity\plugin_data\agy-powertools-mods-windows-tray\`. |

### Build & Test

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

Builds the x64 WinForms binary with Windows' inbox Framework64 `csc.exe` and outputs the ZIP + `.sha256` to `dist\`. Running `test.ps1` requires Python 3.8+.

---

## Attribution & License

Derived from [Agy Powertools PR #385](https://github.com/WhiteBr1ck/agy-powertools/pull/385) by Arcueid77 and implemented per the [Companion Plugin Guidelines](https://github.com/WhiteBr1ck/agy-powertools/blob/beta/docs/COMPANION_PLUGINS.md). Licensed under the [MIT License](LICENSE).
