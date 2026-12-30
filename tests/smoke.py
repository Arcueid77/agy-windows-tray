import ctypes as ct
from ctypes import wintypes as w
import json
import queue
import threading
import shutil
import struct
import subprocess
import sys
import time
from pathlib import Path


USER = ct.WinDLL("user32", use_last_error=True)
SHELL = ct.WinDLL("shell32", use_last_error=True)
ENUM = ct.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
PLUGIN = "agy-powertools-mods-windows-tray"
MARKER = PLUGIN + ".recovery.v1"
HEARTBEAT = "agy-tray-fixture-heartbeat"
TRAY_CAPTION = "Antigravity Windows Tray"
PANEL_CAPTION = TRAY_CAPTION + " Panel"
FIXTURE_CAPTION = "Antigravity Tray Acceptance Fixture"


def bind(library, name, result, *params):
    method = getattr(library, name)
    method.restype = result
    method.argtypes = params
    return method


enum_windows = bind(USER, "EnumWindows", w.BOOL, ENUM, w.LPARAM)
window_text = bind(USER, "GetWindowTextW", ct.c_int, w.HWND, w.LPWSTR, ct.c_int)
set_window_text = bind(USER, "SetWindowTextW", w.BOOL, w.HWND, w.LPCWSTR)
window_thread = bind(USER, "GetWindowThreadProcessId", w.DWORD, w.HWND, ct.POINTER(w.DWORD))
show_window = bind(USER, "ShowWindowAsync", w.BOOL, w.HWND, ct.c_int)
visible = bind(USER, "IsWindowVisible", w.BOOL, w.HWND)
iconic = bind(USER, "IsIconic", w.BOOL, w.HWND)
zoomed = bind(USER, "IsZoomed", w.BOOL, w.HWND)
post = bind(USER, "PostMessageW", w.BOOL, w.HWND, w.UINT, w.WPARAM, w.LPARAM)
get_property = bind(USER, "GetPropW", w.HANDLE, w.HWND, w.LPCWSTR)
set_property = bind(USER, "SetPropW", w.BOOL, w.HWND, w.LPCWSTR, w.HANDLE)
remove_property = bind(USER, "RemovePropW", w.HANDLE, w.HWND, w.LPCWSTR)
register_message = bind(USER, "RegisterWindowMessageW", w.UINT, w.LPCWSTR)
client_rect = bind(USER, "GetClientRect", w.BOOL, w.HWND, ct.POINTER(w.RECT))
child_at = bind(USER, "ChildWindowFromPointEx", w.HWND, w.HWND, w.POINT, w.UINT)
map_points = bind(USER, "MapWindowPoints", ct.c_int, w.HWND, w.HWND, ct.POINTER(w.POINT), w.UINT)
get_parent = bind(USER, "GetParent", w.HWND, w.HWND)


class IconIdentifier(ct.Structure):
    _fields_ = [("size", w.DWORD), ("window", w.HWND), ("id", w.UINT), ("guid", ct.c_byte * 16)]


class IconData(ct.Structure):
    _fields_ = [
        ("size", w.DWORD), ("window", w.HWND), ("id", w.UINT), ("flags", w.UINT),
        ("message", w.UINT), ("icon", w.HICON), ("tip", ct.c_wchar * 128), ("state", w.DWORD),
        ("stateMask", w.DWORD), ("info", ct.c_wchar * 256), ("timeOrVersion", w.UINT),
        ("infoTitle", ct.c_wchar * 64), ("infoFlags", w.DWORD), ("guid", ct.c_byte * 16),
        ("balloonIcon", w.HICON),
    ]


icon_rect = bind(SHELL, "Shell_NotifyIconGetRect", ct.c_long, ct.POINTER(IconIdentifier), ct.POINTER(w.RECT))
notify = bind(SHELL, "Shell_NotifyIconW", w.BOOL, w.DWORD, ct.POINTER(IconData))


def window_for(process, caption):
    found = []

    @ENUM
    def visit(hwnd, _unused):
        owner = w.DWORD()
        window_thread(hwnd, ct.byref(owner))
        if owner.value == process.pid:
            text = ct.create_unicode_buffer(160)
            window_text(hwnd, text, len(text))
            if text.value == caption:
                found.append(hwnd)
        return True

    enum_windows(visit, 0)
    return found[0] if found else None


def wait_for(predicate, label, timeout=9):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = predicate()
        if value:
            return value
        time.sleep(0.08)
    raise AssertionError("Timed out: " + label)


def tray_exists(hwnd):
    identity = IconIdentifier(size=ct.sizeof(IconIdentifier), window=hwnd, id=1)
    return icon_rect(ct.byref(identity), ct.byref(w.RECT())) == 0


def open_panel(helper, tray):
    assert post(tray, 0x8001, 1, 0x205)
    return wait_for(lambda: (p := window_for(helper, PANEL_CAPTION)) and visible(p) and p, "right click opens panel")


def single_click(tray):
    assert post(tray, 0x8001, 1, 0x201) and post(tray, 0x8001, 1, 0x202)


def double_click(tray):
    for message in (0x201, 0x202, 0x203, 0x202):
        assert post(tray, 0x8001, 1, message)


def panel_button(panel, x, y):
    # Address a real button of our temporary helper in 96-DPI layout units.
    rect = w.RECT()
    assert client_rect(panel, ct.byref(rect))
    scale = rect.right / 396
    point = w.POINT(round(x * scale), round(y * scale) + (rect.bottom if y < 0 else 0))
    button = child_at(panel, point, 3)
    if not button or button == panel:
        return None
    while True:
        map_points(panel, button, ct.byref(point), 1)
        panel = button
        button = child_at(panel, point, 3)
        if not button or button == panel:
            return panel


def panel_click(panel, x, y):
    button = wait_for(lambda: panel_button(panel, x, y), f"panel button at {x},{y}")
    assert post(button, 0xF5, 0, 0)  # BM_CLICK


def panel_height(panel):
    rect = w.RECT()
    assert client_rect(panel, ct.byref(rect))
    return rect.bottom


def open_settings(panel):
    home_height = panel_height(panel)
    panel_click(panel, 328, 28)
    # Resizing happens before the scrollable settings panel creates and lays out its children.
    wait_for(lambda: visible(panel) and panel_height(panel) > home_height and
             (b := panel_button(panel, 80, 235)) and get_parent(b) != panel, "gear opens settings within panel")
    return home_height


def end_settings(panel):
    # Scroll to the last row. Settings use the same custom scrollbar at every DPI.
    assert post(panel_button(panel, 26, 27), 0x100, 0x23, 0)
    wait_for(lambda: (b := panel_button(panel, 180, -37)) and get_parent(b) != panel, "settings scrolled to end")
    time.sleep(.15)


def check_pe(executable):
    data = executable.read_bytes()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    assert data[pe:pe + 4] == b"PE\0\0"
    assert struct.unpack_from("<H", data, pe + 4)[0] == 0x8664
    assert struct.unpack_from("<H", data, pe + 24)[0] == 0x20B
    assert struct.unpack_from("<H", data, pe + 24 + 68)[0] == 2  # Windows GUI


def test(package, fixture_path, test_root):
    processes = []
    home = test_root / "Test User Profile"
    plugins = home / ".gemini" / "config" / "plugins"
    sentinel = plugins / "agy-powertools" / "sentinel.txt"
    sentinel.parent.mkdir(parents=True)
    sentinel.write_text("Powertools sibling remains untouched", encoding="utf-8")
    installed = plugins / PLUGIN
    state = home / ".gemini" / "antigravity" / "plugin_data" / PLUGIN
    package_manager = package / "manage.ps1"
    target = installed / "AgyWindowsTray.exe"
    failed = True

    def start(arguments, **kwargs):
        process = subprocess.Popen([str(arg) for arg in arguments], **kwargs)
        processes.append(process)
        return process

    def manage(script, action):
        subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                        str(script), "-Action", action, "-HomeDirectory", str(home)], check=True, timeout=20)

    def launch_fixture(path, minimized=False, caption=FIXTURE_CAPTION):
        process = start([path, caption] + (["minimized"] if minimized else []))
        hwnd = wait_for(lambda: window_for(process, caption), "fixture window")
        wait_for(lambda: visible(hwnd) and iconic(hwnd) == minimized, "fixture placement")
        return process, hwnd

    def launch_tray(*extra_args):
        process = start([target, "--home", home, "--antigravity-exe", fixture_path, *extra_args])
        hwnd = wait_for(lambda: window_for(process, TRAY_CAPTION), "tray message window")
        wait_for(lambda: tray_exists(hwnd), "real shell notification icon")
        return process, hwnd

    def restore_cli():
        assert start([target, "--restore", "--home", home]).wait(timeout=12) == 0

    def minimize(hwnd):
        assert show_window(hwnd, 6)
        wait_for(lambda: not visible(hwnd), "minimized window hidden")
        assert get_property(hwnd, MARKER)
        return wait_for(lambda: next(state.glob("recovery-*.json"), None), "persisted recovery journal")

    try:
        check_pe(package / target.name)
        manage(package_manager, "Install")
        assert target.read_bytes() == (package / target.name).read_bytes()
        print("PASS package x64 GUI and sibling install", flush=True)

        fixture, hwnd = launch_fixture(fixture_path, minimized=True)
        helper, tray = launch_tray()
        duplicate = start([target, "--home", home, "--antigravity-exe", fixture_path])
        assert duplicate.wait(timeout=5) == 0 and helper.poll() is None
        time.sleep(1.5)
        assert visible(hwnd) and iconic(hwnd) and not get_property(hwnd, MARKER)
        single_click(tray)
        wait_for(lambda: visible(hwnd) and not iconic(hwnd), "left click activates an already minimized window")
        time.sleep(1.45)
        assert visible(hwnd) and not iconic(hwnd), (
            "initial restore changed", visible(hwnd), iconic(hwnd), bool(get_property(hwnd, MARKER)),
            "fixture exit", fixture.poll(), "helper exit", helper.poll())
        print("PASS one helper and already-minimized window remains visible after first restore", flush=True)

        for index in range(3):
            if index == 2:
                assert show_window(hwnd, 3)
                wait_for(lambda: zoomed(hwnd), "maximized fixture")
                time.sleep(0.9)
            minimize(hwnd)
            before = get_property(hwnd, HEARTBEAT)
            wait_for(lambda: get_property(hwnd, HEARTBEAT) > before, "background task heartbeat while hidden")
            assert fixture.poll() is None and not visible(hwnd)
            if index == 0:
                panel = open_panel(helper, tray)
                assert not visible(hwnd)
                panel_click(panel, 80, 92)
                wait_for(lambda: not visible(panel), "selected row dismisses panel")
            elif index == 1:
                single_click(tray)
            else:
                double_click(tray)
            wait_for(lambda: visible(hwnd) and not iconic(hwnd), "tray click restores original HWND")
            if index == 2:
                assert zoomed(hwnd)
            time.sleep(0.8)
            assert visible(hwnd) and not iconic(hwnd) and not visible(panel)
        print("PASS three minimize/restore cycles, preserved maximized state and continuous fixture work", flush=True)

        settings_file = state / "settings.json"

        def option(key, value):
            return settings_file.exists() and json.loads(settings_file.read_text(encoding="utf-8")).get(key) == value

        panel = open_panel(helper, tray)
        panel_click(panel, 291, 26)
        wait_for(lambda: option("Quiet", True), "quiet saved from panel")
        open_settings(panel)
        end_settings(panel)
        panel_click(panel, 62, -182)
        wait_for(lambda: option("Lightweight", True), "lightweight saved from panel")
        panel_click(panel, 62, -182)
        wait_for(lambda: option("Lightweight", False), "lightweight disabled from panel")
        panel_click(panel, 26, 27)
        wait_for(lambda: (b := panel_button(panel, 291, 26)) and get_parent(b) == panel, "settings closed")
        assert post(panel_button(panel, 291, 26), 0x100, 0x1B, 0)
        wait_for(lambda: not visible(panel), "escape closes panel")
        assert visible(hwnd)
        panel = open_panel(helper, tray)
        home_height = open_settings(panel)
        panel_click(panel, 80, 235)
        wait_for(lambda: option("HideAtStartup", True), "startup enabled from settings")
        panel_click(panel, 80, 235)
        wait_for(lambda: option("HideAtStartup", False), "startup disabled from settings")
        panel_click(panel, 26, 27)
        wait_for(lambda: visible(panel) and panel_height(panel) == home_height, "back returns to panel")
        open_settings(panel)
        assert post(panel_button(panel, 26, 27), 0x100, 0x1B, 0)
        wait_for(lambda: visible(panel) and panel_height(panel) == home_height, "escape returns to panel")
        single_click(tray)
        wait_for(lambda: not visible(panel) and visible(hwnd) and not iconic(hwnd), "left click dismisses panel and activates window")
        panel = open_panel(helper, tray)
        assert post(panel, 0x6, 1, 0) and post(panel, 0x6, 0, hwnd)  # WM_ACTIVATE, then WA_INACTIVE
        wait_for(lambda: not visible(panel), "panel closes on deactivation")
        print("PASS right-click panel, left-click restore, settings persistence, back, Escape and deactivation", flush=True)

        decoy_path = test_root / "decoy" / fixture_path.name
        decoy_path.parent.mkdir()
        shutil.copyfile(fixture_path, decoy_path)
        decoy, decoy_hwnd = launch_fixture(decoy_path)
        time.sleep(0.85)
        assert show_window(decoy_hwnd, 6)
        time.sleep(1.4)
        assert visible(decoy_hwnd) and iconic(decoy_hwnd) and not get_property(decoy_hwnd, MARKER)
        print("PASS same title and filename at another executable path ignored", flush=True)

        data = IconData(size=ct.sizeof(IconData), window=tray, id=1)
        assert notify(2, ct.byref(data)), "could not remove the test helper icon"
        wait_for(lambda: not tray_exists(tray), "shell lost the test icon")
        assert post(tray, register_message("TaskbarCreated"), 0, 0)
        wait_for(lambda: tray_exists(tray), "TaskbarCreated re-registers a real notification icon")
        print("PASS Explorer restart notification after removing real icon (simulated broadcast)", flush=True)

        # As at first launch, the assistant observes a fresh baseline once the
        # icon returns before accepting another minimize transition.
        time.sleep(1.45)
        minimize(hwnd)
        assert post(tray, 0x10, 0, 0)
        assert helper.wait(timeout=7) == 0
        assert visible(hwnd) and not iconic(hwnd) and fixture.poll() is None
        assert not list(state.glob("recovery-*.json"))
        print("PASS normal helper exit restores and clears journal", flush=True)

        helper, _ = launch_tray()
        time.sleep(0.8)
        journal = minimize(hwnd)
        saved = journal.read_text(encoding="utf-8")
        helper.kill()
        helper.wait(timeout=6)
        assert not visible(hwnd) and journal.exists()
        restore_cli()
        assert visible(hwnd) and not iconic(hwnd) and not journal.exists()
        print("PASS packaged --restore after force-killing only the helper", flush=True)

        helper, _ = launch_tray()
        time.sleep(0.8)
        journal = minimize(hwnd)
        saved = journal.read_text(encoding="utf-8")
        helper.kill()
        helper.wait(timeout=6)
        assert post(hwnd, 0x80C1, 0, 0)
        new_window = wait_for(lambda: (candidate := window_for(fixture, FIXTURE_CAPTION)) and candidate != hwnd and candidate,
                              "new window in the same process")
        wait_for(lambda: visible(new_window) and iconic(new_window), "new window starts minimized")
        restore_cli()
        assert iconic(new_window) and not journal.exists()
        reused = json.loads(saved)
        reused["Windows"][0]["Window"]["Handle"] = new_window
        journal.write_text(json.dumps(reused), encoding="utf-8")
        restore_cli()
        assert visible(new_window) and iconic(new_window) and not journal.exists()
        print("PASS expired window and simulated HWND reuse with matching process are ignored", flush=True)

        assert post(new_window, 0x10, 0, 0)
        assert fixture.wait(timeout=6) == 0
        fixture, hwnd = launch_fixture(fixture_path, minimized=True)
        restarted = json.loads(saved)
        item = restarted["Windows"][0]
        owner_pid = w.DWORD()
        item["Window"]["Thread"] = window_thread(hwnd, ct.byref(owner_pid))
        item["Window"]["Pid"] = owner_pid.value
        item["Window"]["Handle"] = hwnd
        assert set_property(hwnd, MARKER, item["Marker"])
        journal.write_text(json.dumps(restarted), encoding="utf-8")
        restore_cli()
        assert iconic(hwnd) and not journal.exists()
        remove_property(hwnd, MARKER)
        print("PASS process restart rejects a stale creation timestamp even with a matching marker", flush=True)

        assert show_window(hwnd, 9)
        wait_for(lambda: not iconic(hwnd), "restore fixture for minimize toggle test")
        helper, tray = launch_tray("--no-hide-on-minimize")
        time.sleep(0.8)
        assert show_window(hwnd, 6)
        wait_for(lambda: visible(hwnd) and iconic(hwnd), "fixture minimized to taskbar")
        time.sleep(1.2)
        assert visible(hwnd) and iconic(hwnd) and not get_property(hwnd, MARKER)
        assert not list(state.glob("recovery-*.json"))
        assert show_window(hwnd, 9)
        wait_for(lambda: visible(hwnd) and not iconic(hwnd), "restore fixture before close-to-tray check")
        time.sleep(0.5)
        assert start([target, "--hide-foreground", "--home", home]).wait(timeout=8) == 0
        wait_for(lambda: not visible(hwnd), "close-to-tray still hides when minimize-to-tray is disabled")
        assert get_property(hwnd, MARKER)
        double_click(tray)
        wait_for(lambda: visible(hwnd) and not iconic(hwnd), "tray click restores window hidden via --hide-foreground")
        assert post(tray, 0x10, 0, 0)
        assert helper.wait(timeout=7) == 0
        print("PASS --no-hide-on-minimize keeps minimized windows on taskbar while preserving close-to-tray", flush=True)

        state.mkdir(parents=True, exist_ok=True)
        settings_file = state / "settings.json"
        settings_file.write_text(json.dumps({"SchemaVersion": 1, "HideOnMinimize": False}), encoding="utf-8")
        helper, tray = launch_tray()
        time.sleep(0.8)
        assert show_window(hwnd, 6)
        wait_for(lambda: visible(hwnd) and iconic(hwnd), "fixture minimized under settings.json")
        time.sleep(1.2)
        assert visible(hwnd) and iconic(hwnd) and not get_property(hwnd, MARKER)
        assert post(tray, 0x10, 0, 0)
        assert helper.wait(timeout=7) == 0
        assert show_window(hwnd, 9)
        wait_for(lambda: visible(hwnd) and not iconic(hwnd), "restore fixture before --hide-on-minimize override test")
        print("PASS persisted settings.json disables minimize-to-tray on startup", flush=True)

        # Test the private sidecar protocol without connecting to a real browser.
        # Antigravity 2.43.1 truncates the Win32 caption but the renderer sends its full title.
        second_title = "(1) 检查本地插件更新 - workspace ..."
        second_page_title = "(1) 检查本地插件更新 - workspace - Antigravity"
        second, other = launch_fixture(fixture_path, caption=second_title)
        settings_file.write_text(json.dumps({"SchemaVersion": 2, "HideOnMinimize": False,
                                            "RestoreRecent": True, "Notify": False}), encoding="utf-8")

        def start_bridge(*flags):
            child = start([target, "--home", home, "--antigravity-exe", fixture_path, "--sidecar", *flags],
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8", bufsize=1)
            lines = queue.Queue()

            def read():
                for line in child.stdout:
                    lines.put(line.strip())

            threading.Thread(target=read, daemon=True).start()
            tray_hwnd = wait_for(lambda: window_for(child, TRAY_CAPTION), "bridge window")
            wait_for(lambda: tray_exists(tray_hwnd), "bridge icon")

            def send(item):
                child.stdin.write(json.dumps(item) + "\n")
                child.stdin.flush()

            return child, tray_hwnd, lines, send

        helper, tray, replies, send = start_bridge()
        assert replies.get(timeout=4) == "on"
        for key, caption in [(1, FIXTURE_CAPTION), (2, second_page_title)]:
            send(dict(kind="status", id=key, title=caption, state="running", busy=True))
            assert replies.get(timeout=4) == f"arm {key} 1"
        send(dict(kind="close", id=3, seq=99))
        assert replies.get(timeout=4) == "ack 3 99 0"
        assert visible(hwnd) and visible(other)
        # Simulate a navigation between polls, then a legitimate unread-count change.
        assert set_window_text(other, "Different conversation - ...")
        send(dict(kind="close", id=2, seq=98))
        assert replies.get(timeout=4) == "ack 2 98 0"
        assert visible(hwnd) and visible(other)
        assert set_window_text(other, second_title)
        send(dict(kind="status", id=2, title=second_page_title, state="running", busy=True))
        assert replies.get(timeout=4) == "arm 2 1"
        assert set_window_text(other, "检查本地插件更新 - workspace - An…")
        for key in (1, 2):
            send(dict(kind="close", id=key, seq=1))
        assert {replies.get(timeout=6), replies.get(timeout=6)} == {"ack 1 1 1", "ack 2 1 1"}
        assert not visible(hwnd) and not visible(other)
        single_click(tray)
        wait_for(lambda: visible(other) and not visible(hwnd), "only most recent restored")
        time.sleep(0.65)
        assert not visible(hwnd)
        send(dict(kind="stop"))
        assert helper.wait(timeout=8) == 0
        assert visible(hwnd) and visible(other)
        print("PASS two attributed closes, truncated title changed after arm, stale/unknown targets rejected, recent-only restore and clean stop", flush=True)

        settings_file.write_text(json.dumps({"SchemaVersion": 2, "HideOnMinimize": False, "Notify": False}), encoding="utf-8")
        helper, tray, replies, send = start_bridge()
        assert replies.get(timeout=4) == "on"
        for key, title, status in [(1, FIXTURE_CAPTION, "running"), (2, second_page_title, "waiting")]:
            send(dict(kind="status", id=key, title=title, state=status, busy=True, fiveHour=64, weekly=32,
                      quotaAt=int(time.time() * 1000)))
            assert replies.get(timeout=4) == f"arm {key} 1"
        panel = open_panel(helper, tray)
        panel_click(panel, 320, -31)
        wait_for(lambda: not visible(hwnd) and not visible(other) and not visible(panel), "panel hides both windows")
        single_click(tray)
        wait_for(lambda: visible(hwnd) and visible(other) and not visible(panel), "default left click restores all")
        panel = open_panel(helper, tray)
        panel_click(panel, 320, -31)
        wait_for(lambda: not visible(hwnd) and not visible(other) and not visible(panel), "hide both again")
        panel = open_panel(helper, tray)
        panel_click(panel, 80, 154)
        wait_for(lambda: visible(other) and not visible(hwnd), "first task restores only the waiting window")
        panel = open_panel(helper, tray)
        search = panel_button(panel, 90, 73)
        panel_click(panel, 90, 73)
        editor = wait_for(lambda: (b := panel_button(panel, 90, 73)) and b != search and b, "search editor")
        for letter in "fixture":
            assert post(editor, 0x102, ord(letter), 0)
        assert post(editor, 0x100, 0x0D, 0)
        wait_for(lambda: visible(hwnd) and not visible(panel), "search and Enter restore the matching window")
        panel = open_panel(helper, tray)
        panel_click(panel, 320, -31)
        wait_for(lambda: not visible(hwnd) and not visible(other), "panel hides both after search")
        panel = open_panel(helper, tray)
        open_settings(panel)
        end_settings(panel)
        panel_click(panel, 62, -182)
        assert replies.get(timeout=4) == "off"
        panel_click(panel, 62, -182)
        assert replies.get(timeout=4) == "on"
        panel_click(panel, 26, 27)
        wait_for(lambda: (b := panel_button(panel, 329, -31)) and get_parent(b) == panel, "restore button on main panel")
        panel_click(panel, 329, -31)
        wait_for(lambda: visible(hwnd) and visible(other) and not visible(panel), "panel restores all")
        panel = open_panel(helper, tray)
        panel_click(panel, 330, 112)
        time.sleep(.2)
        panel_click(panel, 366, 154)
        wait_for(lambda: visible(hwnd) != visible(other), "one row hide button")
        open_settings(panel)
        end_settings(panel)
        panel_click(panel, 295, -81)
        assert helper.wait(timeout=7) == 0
        assert visible(hwnd) and visible(other)
        print("PASS panel task priority, search, single-window hide, hide/restore all, bridge switch and exit with recovery", flush=True)

        helper, tray, replies, send = start_bridge("--lightweight")
        assert replies.get(timeout=4) == "off"
        helper.stdin.close()
        assert helper.wait(timeout=8) == 0
        subprocess.run(["node", str(Path(__file__).with_name("bridge-smoke.mjs")), str(installed), str(home),
                        str(fixture_path), FIXTURE_CAPTION, second_page_title], check=True, timeout=25)
        assert visible(hwnd) and visible(other) and not get_property(hwnd, MARKER) and not get_property(other, MARKER)
        print("PASS packaged Node launcher and native helper route two mocked CDP closes over real pipes", flush=True)
        assert post(other, 0x10, 0, 0)
        assert second.wait(timeout=6) == 0
        print("PASS lightweight mode disables CDP and handles sidecar disconnect", flush=True)

        # Use the real temporary helper pipes with a synthetic session list and a fixture-only executable path.
        settings_file.write_text(json.dumps({"SchemaVersion": 2, "HideOnMinimize": False, "ClickPanel": True}), encoding="utf-8")
        helper, tray, replies, send = start_bridge()
        assert replies.get(timeout=4) == "on"
        sessions = [dict(op=41, title="Recent session", state="idle", seconds=8),
                    dict(op=42, title="Priority session", state="waiting", seconds=3)]
        send(dict(kind="status", id=7, title=FIXTURE_CAPTION, sessions=sessions, canNavigate=True))
        assert replies.get(timeout=4) == "arm 7 1"
        single_click(tray)
        panel = wait_for(lambda: (p := window_for(helper, PANEL_CAPTION)) and visible(p) and p, "left-click panel")
        panel_click(panel, 80, 156)
        assert replies.get(timeout=4) == "select 7 42"
        wait_for(lambda: not visible(panel), "session selection dismisses panel")
        send(dict(kind="status", id=7, title=FIXTURE_CAPTION, sessions=sessions, canNavigate=False))
        assert replies.get(timeout=4) == "arm 7 1"
        panel = open_panel(helper, tray)
        panel_click(panel, 80, 156)
        wait_for(lambda: not visible(panel), "read-only session wakes the fixture")
        panel = open_panel(helper, tray)
        panel_click(panel, 320, -31)
        wait_for(lambda: not visible(hwnd) and not visible(panel), "hide before quit")
        panel = open_panel(helper, tray)
        panel_click(panel, 78, -31)
        assert replies.get(timeout=4) == "off"  # no select command from a read-only row
        assert helper.wait(timeout=8) == 0 and fixture.wait(timeout=6) == 0
        print("PASS left-click panel, session selection over pipes, read-only wake and direct WM_CLOSE to fixture", flush=True)
        fixture, hwnd = launch_fixture(fixture_path)
        settings_file.write_text(json.dumps({"SchemaVersion": 2, "HideOnMinimize": False, "HideAtStartup": True}), encoding="utf-8")
        saved_settings = settings_file.read_bytes()
        helper, tray = launch_tray()
        wait_for(lambda: not visible(hwnd) and get_property(hwnd, MARKER), "startup hide")
        extra = installed / "user-note.txt"
        extra.write_text("keep", encoding="utf-8")
        manage(package_manager, "Upgrade")
        assert helper.wait(timeout=8) == 0 and visible(hwnd)
        assert settings_file.read_bytes() == saved_settings and extra.read_text(encoding="utf-8") == "keep"
        assert target.read_bytes() == (package / target.name).read_bytes()
        extra.unlink()
        print("PASS startup hide and upgrade restores windows, keeps settings and extra files", flush=True)

        settings_file.write_text(json.dumps({"SchemaVersion": 1, "HideOnMinimize": False}), encoding="utf-8")
        helper, _ = launch_tray("--hide-on-minimize")
        time.sleep(0.8)
        minimize(hwnd)
        manage(installed / "manage.ps1", "Uninstall")
        assert helper.wait(timeout=6) == 0
        assert visible(hwnd) and not iconic(hwnd) and fixture.poll() is None
        assert not installed.exists() and not state.exists() and not get_property(hwnd, MARKER)
        assert sentinel.read_text(encoding="utf-8") == "Powertools sibling remains untouched"
        print("PASS --hide-on-minimize override and uninstall restores window and removes owned state including settings.json", flush=True)
        failed = False
    finally:
        if target.exists():
            try:
                restore_cli()
            except (AssertionError, OSError, subprocess.TimeoutExpired):
                pass
        for process in reversed(processes):
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=5)
        if failed:
            print("Fixture files kept at " + str(test_root), flush=True)


if __name__ == "__main__":
    test(*(Path(arg).resolve() for arg in sys.argv[1:]))
