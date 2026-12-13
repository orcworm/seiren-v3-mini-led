#!/usr/bin/env python3
"""Read/control the Razer Seiren V3 Mini front LED via C-Media HID Report ID 1 (XDATA).

Zero-flash, volatile register control over standard Windows HID (MI_02).
Unplugging the microphone restores stock defaults immediately unless the
background daemon is installed.

Usage (from WSL via Windows Python, or directly on Windows):
  py.exe ledctl.py read          # read-only check of GPIO/LED/mute registers
  py.exe ledctl.py disable-red   # set red LED pin (GPIO3) to input (high-Z)
  py.exe ledctl.py enable-red    # restore red LED pin (GPIO3) to output
  py.exe ledctl.py red-off       # clear red LED bit in GPIO output register (0x00C0)
  py.exe ledctl.py daemon        # run zero-CPU Win32 listener (logon/wake/USB arrival)
  py.exe ledctl.py install       # copy to %LOCALAPPDATA%, register logon startup, start daemon
  py.exe ledctl.py uninstall     # stop daemon, remove startup entry and installed files
  py.exe ledctl.py status        # show install state, daemon process, and live mic registers
"""
import ctypes
from ctypes import wintypes as W
import datetime
import os
import shutil
import subprocess
import sys
import time

HID = ctypes.WinDLL("hid", use_last_error=True)
K32 = ctypes.WinDLL("kernel32", use_last_error=True)
SETUPAPI = ctypes.WinDLL("setupapi", use_last_error=True)
USER32 = ctypes.WinDLL("user32", use_last_error=True)

LRESULT = ctypes.c_ssize_t
WPARAM = ctypes.c_size_t
LPARAM = ctypes.c_ssize_t
WNDPROC = ctypes.WINFUNCTYPE(LRESULT, W.HWND, W.UINT, WPARAM, LPARAM)

K32.CreateFileW.restype = W.HANDLE
K32.CreateFileW.argtypes = [W.LPCWSTR, W.DWORD, W.DWORD, ctypes.c_void_p, W.DWORD, W.DWORD, W.HANDLE]
K32.CloseHandle.argtypes = [W.HANDLE]
K32.CreateEventW.restype = W.HANDLE
K32.CreateEventW.argtypes = [ctypes.c_void_p, W.BOOL, W.BOOL, W.LPCWSTR]
K32.ResetEvent.argtypes = [W.HANDLE]
K32.WaitForSingleObject.argtypes = [W.HANDLE, W.DWORD]
K32.CancelIo.argtypes = [W.HANDLE]
K32.ReadFile.argtypes = [W.HANDLE, ctypes.c_void_p, W.DWORD, ctypes.c_void_p, ctypes.c_void_p]
K32.GetOverlappedResult.argtypes = [W.HANDLE, ctypes.c_void_p, ctypes.c_void_p, W.BOOL]
K32.CreateMutexW.restype = W.HANDLE
K32.CreateMutexW.argtypes = [ctypes.c_void_p, W.BOOL, W.LPCWSTR]
K32.GetModuleHandleW.restype = W.HMODULE
K32.GetModuleHandleW.argtypes = [W.LPCWSTR]

HID.HidD_GetHidGuid.argtypes = [ctypes.c_void_p]
HID.HidD_GetPreparsedData.argtypes = [W.HANDLE, ctypes.POINTER(ctypes.c_void_p)]
HID.HidD_FreePreparsedData.argtypes = [ctypes.c_void_p]
HID.HidP_GetCaps.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
HID.HidD_SetOutputReport.argtypes = [W.HANDLE, ctypes.c_void_p, W.ULONG]
HID.HidD_GetInputReport.argtypes = [W.HANDLE, ctypes.c_void_p, W.ULONG]

SETUPAPI.SetupDiGetClassDevsW.restype = ctypes.c_void_p
SETUPAPI.SetupDiGetClassDevsW.argtypes = [ctypes.c_void_p, W.LPCWSTR, W.HWND, W.DWORD]
SETUPAPI.SetupDiEnumDeviceInterfaces.argtypes = [
    ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, W.DWORD, ctypes.c_void_p
]
SETUPAPI.SetupDiGetDeviceInterfaceDetailW.argtypes = [
    ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, W.DWORD, ctypes.POINTER(W.DWORD), ctypes.c_void_p
]
SETUPAPI.SetupDiDestroyDeviceInfoList.argtypes = [ctypes.c_void_p]

USER32.DefWindowProcW.restype = LRESULT
USER32.DefWindowProcW.argtypes = [W.HWND, W.UINT, WPARAM, LPARAM]
USER32.RegisterClassExW.restype = W.ATOM
USER32.RegisterClassExW.argtypes = [ctypes.c_void_p]
USER32.CreateWindowExW.restype = W.HWND
USER32.CreateWindowExW.argtypes = [
    W.DWORD, W.LPCWSTR, W.LPCWSTR, W.DWORD,
    ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
    W.HWND, W.HMENU, W.HINSTANCE, ctypes.c_void_p,
]
USER32.DestroyWindow.argtypes = [W.HWND]
USER32.FindWindowW.restype = W.HWND
USER32.FindWindowW.argtypes = [W.LPCWSTR, W.LPCWSTR]
USER32.PostMessageW.argtypes = [W.HWND, W.UINT, WPARAM, LPARAM]
USER32.PostQuitMessage.argtypes = [ctypes.c_int]
USER32.GetMessageW.argtypes = [ctypes.c_void_p, W.HWND, W.UINT, W.UINT]
USER32.TranslateMessage.argtypes = [ctypes.c_void_p]
USER32.DispatchMessageW.argtypes = [ctypes.c_void_p]
USER32.SetTimer.restype = ctypes.c_size_t
USER32.SetTimer.argtypes = [W.HWND, ctypes.c_size_t, W.UINT, ctypes.c_void_p]
USER32.KillTimer.argtypes = [W.HWND, ctypes.c_size_t]
USER32.RegisterDeviceNotificationW.restype = ctypes.c_void_p
USER32.RegisterDeviceNotificationW.argtypes = [W.HANDLE, ctypes.c_void_p, W.DWORD]
USER32.UnregisterDeviceNotification.argtypes = [ctypes.c_void_p]

GENERIC_READ = 0x80000000
GENERIC_WRITE = 0x40000000
FILE_SHARE_RW = 3
OPEN_EXISTING = 3
FILE_FLAG_OVERLAPPED = 0x40000000
INVALID_HANDLE_VALUE = W.HANDLE(-1).value
ERROR_ALREADY_EXISTS = 183

WM_DESTROY = 0x0002
WM_CLOSE = 0x0010
WM_TIMER = 0x0113
WM_POWERBROADCAST = 0x0218
WM_DEVICECHANGE = 0x0219
PBT_APMRESUMECRITICAL = 0x0006
PBT_APMRESUMESUSPEND = 0x0007
PBT_APMRESUMEAUTOMATIC = 0x0012
DBT_DEVICEARRIVAL = 0x8000
DBT_DEVTYP_DEVICEINTERFACE = 0x00000005
DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000

REG_GPIO_OUT = 0x00C0   # bit 3 (0x08) = red LED, bit 4 (0x10) = green LED
REG_GPIO_IN = 0x00C2    # bit 0 (0x01) = tap-to-mute sensor
REG_GPIO_DIR = 0x00C4   # 1 = output, 0 = input (high-Z); boot default 0xFE
REG_MUTE_STATE = 0xF0BE # 0 = live/unmuted, 1 = muted
RED_BIT = 0x08
GREEN_BIT = 0x10
FORBIDDEN_ADDRS = {0x00BD}  # writing bit 0 here triggers DFU/reboot

APP_NAME = "SeirenV3MiniLed"
WINDOW_CLASS = "SeirenV3MiniLedDaemonWnd"
MUTEX_NAME = "Local\\SeirenV3MiniLedDaemonMutex"
RUN_REG_PATH = r"Software\Microsoft\Windows\CurrentVersion\Run"


class GUID(ctypes.Structure):
    _fields_ = [("Data1", W.DWORD), ("Data2", W.WORD), ("Data3", W.WORD), ("Data4", ctypes.c_ubyte * 8)]


class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
    _fields_ = [("cbSize", W.DWORD), ("InterfaceClassGuid", GUID), ("Flags", W.DWORD), ("Reserved", ctypes.c_void_p)]


class HIDP_CAPS(ctypes.Structure):
    _fields_ = [
        ("Usage", W.USHORT), ("UsagePage", W.USHORT),
        ("InputReportByteLength", W.USHORT), ("OutputReportByteLength", W.USHORT),
        ("FeatureReportByteLength", W.USHORT), ("Reserved", W.USHORT * 17),
        ("NumberLinkCollectionNodes", W.USHORT),
        ("NumberInputButtonCaps", W.USHORT), ("NumberInputValueCaps", W.USHORT),
        ("NumberInputDataIndices", W.USHORT),
        ("NumberOutputButtonCaps", W.USHORT), ("NumberOutputValueCaps", W.USHORT),
        ("NumberOutputDataIndices", W.USHORT),
        ("NumberFeatureButtonCaps", W.USHORT), ("NumberFeatureValueCaps", W.USHORT),
        ("NumberFeatureDataIndices", W.USHORT),
    ]


class OVERLAPPED(ctypes.Structure):
    _fields_ = [
        ("Internal", ctypes.c_void_p), ("InternalHigh", ctypes.c_void_p),
        ("Offset", W.DWORD), ("OffsetHigh", W.DWORD), ("hEvent", W.HANDLE),
    ]


class WNDCLASSEXW(ctypes.Structure):
    _fields_ = [
        ("cbSize", W.UINT), ("style", W.UINT), ("lpfnWndProc", WNDPROC),
        ("cbClsExtra", ctypes.c_int), ("cbWndExtra", ctypes.c_int),
        ("hInstance", W.HINSTANCE), ("hIcon", W.HICON), ("hCursor", W.HANDLE),
        ("hbrBackground", W.HBRUSH), ("lpszMenuName", W.LPCWSTR),
        ("lpszClassName", W.LPCWSTR), ("hIconSm", W.HICON),
    ]


class DEV_BROADCAST_HDR(ctypes.Structure):
    _fields_ = [("dbch_size", W.DWORD), ("dbch_devicetype", W.DWORD), ("dbch_reserved", W.DWORD)]


class DEV_BROADCAST_DEVICEINTERFACE_W(ctypes.Structure):
    _fields_ = [
        ("dbcc_size", W.DWORD), ("dbcc_devicetype", W.DWORD), ("dbcc_reserved", W.DWORD),
        ("dbcc_classguid", GUID), ("dbcc_name", W.WCHAR * 1),
    ]


def install_dir():
    return os.path.join(os.environ.get("LOCALAPPDATA", os.path.expanduser("~")), APP_NAME)


def installed_script_path():
    return os.path.join(install_dir(), "seiren_led_daemon.pyw")


def log_path():
    return os.path.join(install_dir(), "ledctl.log")


def write_log(msg):
    try:
        os.makedirs(install_dir(), exist_ok=True)
        p = log_path()
        # Keep log tiny (< 64 KB)
        if os.path.exists(p) and os.path.getsize(p) > 65536:
            with open(p, "r", encoding="utf-8", errors="replace") as f:
                tail = f.readlines()[-200:]
            with open(p, "w", encoding="utf-8") as f:
                f.writelines(tail)
        ts = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        with open(p, "a", encoding="utf-8") as f:
            f.write(f"[{ts}] {msg}\n")
    except OSError:
        pass


def is_target_hid_path(path):
    low = path.lower()
    return "vid_1532" in low and "pid_056a" in low and "mi_02" in low


def find_mic_path():
    guid = GUID()
    HID.HidD_GetHidGuid(ctypes.byref(guid))
    hdev = SETUPAPI.SetupDiGetClassDevsW(ctypes.byref(guid), None, None, 0x12)  # PRESENT | DEVICEINTERFACE
    if not hdev or hdev == INVALID_HANDLE_VALUE:
        raise RuntimeError(f"SetupDiGetClassDevsW failed err={ctypes.get_last_error()}")
    try:
        idx = 0
        while True:
            iface = SP_DEVICE_INTERFACE_DATA()
            iface.cbSize = ctypes.sizeof(iface)
            if not SETUPAPI.SetupDiEnumDeviceInterfaces(hdev, None, ctypes.byref(guid), idx, ctypes.byref(iface)):
                break
            idx += 1
            req = W.DWORD(0)
            SETUPAPI.SetupDiGetDeviceInterfaceDetailW(hdev, ctypes.byref(iface), None, 0, ctypes.byref(req), None)
            if req.value == 0:
                continue
            buf = (ctypes.c_ubyte * req.value)()
            cb = 8 if ctypes.sizeof(ctypes.c_void_p) == 8 else 6
            ctypes.memmove(buf, ctypes.byref(W.DWORD(cb)), 4)
            if not SETUPAPI.SetupDiGetDeviceInterfaceDetailW(
                hdev, ctypes.byref(iface), buf, req.value, ctypes.byref(req), None
            ):
                continue
            path = ctypes.wstring_at(ctypes.addressof(buf) + 4)
            if is_target_hid_path(path):
                return path
    finally:
        SETUPAPI.SetupDiDestroyDeviceInfoList(hdev)
    raise FileNotFoundError("Razer Seiren V3 Mini (VID_1532&PID_056A&MI_02) not found.")


class SeirenHID:
    def __init__(self, path=None):
        self.path = path or find_mic_path()
        self.h = K32.CreateFileW(self.path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, None, OPEN_EXISTING, 0, None)
        if self.h == INVALID_HANDLE_VALUE:
            raise OSError(f"Failed to open {self.path}, err={ctypes.get_last_error()}")
        pp = ctypes.c_void_p()
        if not HID.HidD_GetPreparsedData(self.h, ctypes.byref(pp)):
            K32.CloseHandle(self.h)
            self.h = None
            raise OSError(f"HidD_GetPreparsedData failed err={ctypes.get_last_error()}")
        try:
            caps = HIDP_CAPS()
            HID.HidP_GetCaps(pp, ctypes.byref(caps))
            self.in_len = caps.InputReportByteLength
            self.out_len = caps.OutputReportByteLength
        finally:
            HID.HidD_FreePreparsedData(pp)

    def close(self):
        if self.h and self.h != INVALID_HANDLE_VALUE:
            K32.CloseHandle(self.h)
            self.h = None

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()

    def read_xdata(self, addr, length):
        if not (1 <= length <= 10):
            raise ValueError("length must be 1..10")
        out = (ctypes.c_ubyte * self.out_len)()
        out[0] = 0x01
        out[1] = 0x00
        out[2] = 0xFE
        out[3] = length
        out[4] = (addr >> 8) & 0xFF
        out[5] = addr & 0xFF
        if not HID.HidD_SetOutputReport(self.h, out, self.out_len):
            raise OSError(f"HidD_SetOutputReport (read setup) failed err={ctypes.get_last_error()}")
        inp = (ctypes.c_ubyte * self.in_len)()
        inp[0] = 0x01
        if not HID.HidD_GetInputReport(self.h, inp, self.in_len):
            raise OSError(f"HidD_GetInputReport failed err={ctypes.get_last_error()}")
        raw = bytes(inp)
        echo_addr = (raw[3] << 8) | raw[4]
        if echo_addr != addr:
            raise OSError(f"Unexpected read echo addr 0x{echo_addr:04x} != 0x{addr:04x} (raw={raw[:16].hex(' ')})")
        return raw[6:6 + length]

    def write_xdata(self, addr, data):
        data = bytes(data)
        if not (1 <= len(data) <= 12):
            raise ValueError("data length must be 1..12")
        for i in range(len(data)):
            if (addr + i) in FORBIDDEN_ADDRS:
                raise ValueError(f"Refusing to write forbidden address 0x{addr + i:04x}")
        out = (ctypes.c_ubyte * self.out_len)()
        out[0] = 0x01
        out[1] = (addr >> 8) & 0xFF
        out[2] = addr & 0xFF
        out[3] = len(data)
        for i, b in enumerate(data):
            out[4 + i] = b
        if not HID.HidD_SetOutputReport(self.h, out, self.out_len):
            raise OSError(f"HidD_SetOutputReport (write) failed err={ctypes.get_last_error()}")


def apply_disable_red():
    with SeirenHID() as dev:
        cur_dir = dev.read_xdata(REG_GPIO_DIR, 1)[0]
        new_dir = cur_dir & ~RED_BIT
        changed = False
        if cur_dir != new_dir:
            dev.write_xdata(REG_GPIO_DIR, [new_dir])
            changed = True
        cur_out = dev.read_xdata(REG_GPIO_OUT, 1)[0]
        if cur_out & RED_BIT:
            dev.write_xdata(REG_GPIO_OUT, [cur_out & ~RED_BIT])
            changed = True
        verify = dev.read_xdata(REG_GPIO_DIR, 1)[0]
        return cur_dir, verify, changed


def dump_state(dev):
    gpio = dev.read_xdata(0x00C0, 6)
    mute = dev.read_xdata(REG_MUTE_STATE, 1)[0]
    g_out, g_in, g_dir = gpio[0], gpio[2], gpio[4]
    print(f"Device:   {dev.path}")
    print(f"Reports:  in={dev.in_len} out={dev.out_len}")
    print(f"0x00C0..5: {gpio.hex(' ')}")
    print(f"  GPIO_OUT (0x00C0) = 0x{g_out:02x}  (green={'ON' if g_out & GREEN_BIT else 'off'}, red={'ON' if g_out & RED_BIT else 'off'})")
    print(f"  GPIO_IN  (0x00C2) = 0x{g_in:02x}")
    print(f"  GPIO_DIR (0x00C4) = 0x{g_dir:02x}  (green={'OUT' if g_dir & GREEN_BIT else 'IN'}, red={'OUT' if g_dir & RED_BIT else 'IN'})")
    print(f"  MUTE     (0xF0BE) = {mute} ({'MUTED' if mute == 1 else 'LIVE' if mute == 0 else 'unknown'})")


def run_daemon():
    mutex = K32.CreateMutexW(None, False, MUTEX_NAME)
    if not mutex:
        write_log(f"CreateMutexW failed err={ctypes.get_last_error()}")
        return
    if ctypes.get_last_error() == ERROR_ALREADY_EXISTS:
        K32.CloseHandle(mutex)
        return

    # Retry schedule in ms after startup / USB arrival / wake from sleep
    RETRY_DELAYS = [250, 1000, 3000]
    state = {"reason": "startup", "step": 0}
    TIMER_APPLY = 1

    def schedule_apply(hwnd, reason):
        state["reason"] = reason
        state["step"] = 0
        USER32.SetTimer(hwnd, TIMER_APPLY, RETRY_DELAYS[0], None)

    def try_apply(hwnd):
        USER32.KillTimer(hwnd, TIMER_APPLY)
        try:
            old_dir, new_dir, changed = apply_disable_red()
            if changed:
                write_log(f"Applied ({state['reason']}): GPIO_DIR 0x{old_dir:02x} -> 0x{new_dir:02x}")
            elif state["step"] == 0:
                write_log(f"Verified ({state['reason']}): GPIO_DIR already 0x{new_dir:02x}")
            # On wake, do one extra follow-up check in case USB bus resets slightly after PBT_APMRESUME
            if state["reason"].startswith("resume") and state["step"] == 0:
                state["step"] = 1
                USER32.SetTimer(hwnd, TIMER_APPLY, 2500, None)
        except Exception as e:
            state["step"] += 1
            if state["step"] < len(RETRY_DELAYS):
                USER32.SetTimer(hwnd, TIMER_APPLY, RETRY_DELAYS[state["step"]], None)
            else:
                write_log(f"Skipped ({state['reason']}): {e}")

    @WNDPROC
    def wnd_proc(hwnd, msg, wparam, lparam):
        if msg == WM_TIMER and wparam == TIMER_APPLY:
            try_apply(hwnd)
            return 0
        if msg == WM_DEVICECHANGE and wparam == DBT_DEVICEARRIVAL and lparam:
            hdr = ctypes.cast(lparam, ctypes.POINTER(DEV_BROADCAST_HDR)).contents
            if hdr.dbch_devicetype == DBT_DEVTYP_DEVICEINTERFACE:
                name = ctypes.wstring_at(lparam + 28)
                if is_target_hid_path(name):
                    schedule_apply(hwnd, "usb-arrival")
            return 1
        if msg == WM_POWERBROADCAST and wparam in (
            PBT_APMRESUMEAUTOMATIC, PBT_APMRESUMESUSPEND, PBT_APMRESUMECRITICAL
        ):
            schedule_apply(hwnd, f"resume-0x{wparam:x}")
            return 1
        if msg == WM_CLOSE:
            USER32.DestroyWindow(hwnd)
            return 0
        if msg == WM_DESTROY:
            USER32.PostQuitMessage(0)
            return 0
        return USER32.DefWindowProcW(hwnd, msg, wparam, lparam)

    hinst = K32.GetModuleHandleW(None)
    wc = WNDCLASSEXW()
    wc.cbSize = ctypes.sizeof(wc)
    wc.lpfnWndProc = wnd_proc
    wc.hInstance = hinst
    wc.lpszClassName = WINDOW_CLASS
    USER32.RegisterClassExW(ctypes.byref(wc))

    # Top-level hidden window (NOT HWND_MESSAGE) so we receive WM_POWERBROADCAST and WM_DEVICECHANGE
    hwnd = USER32.CreateWindowExW(0, WINDOW_CLASS, APP_NAME, 0, 0, 0, 0, 0, None, None, hinst, None)
    if not hwnd:
        write_log(f"CreateWindowExW failed err={ctypes.get_last_error()}")
        K32.CloseHandle(mutex)
        return

    hid_guid = GUID()
    HID.HidD_GetHidGuid(ctypes.byref(hid_guid))
    filt = DEV_BROADCAST_DEVICEINTERFACE_W()
    filt.dbcc_size = ctypes.sizeof(filt)
    filt.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE
    filt.dbcc_classguid = hid_guid
    hdevnotify = USER32.RegisterDeviceNotificationW(hwnd, ctypes.byref(filt), DEVICE_NOTIFY_WINDOW_HANDLE)
    if not hdevnotify:
        write_log(f"RegisterDeviceNotificationW failed err={ctypes.get_last_error()}")

    write_log(f"Daemon started (pid={os.getpid()})")
    schedule_apply(hwnd, "startup")

    msg = W.MSG()
    while USER32.GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
        USER32.TranslateMessage(ctypes.byref(msg))
        USER32.DispatchMessageW(ctypes.byref(msg))

    if hdevnotify:
        USER32.UnregisterDeviceNotification(hdevnotify)
    write_log("Daemon stopped")
    K32.CloseHandle(mutex)


def stop_running_daemon():
    hwnd = USER32.FindWindowW(WINDOW_CLASS, APP_NAME)
    if not hwnd:
        return False
    USER32.PostMessageW(hwnd, WM_CLOSE, 0, 0)
    for _ in range(20):
        time.sleep(0.1)
        if not USER32.FindWindowW(WINDOW_CLASS, APP_NAME):
            return True
    return True


def do_install():
    import winreg
    stop_running_daemon()
    dst_dir = install_dir()
    os.makedirs(dst_dir, exist_ok=True)
    dst = installed_script_path()
    src = os.path.abspath(__file__)
    if os.path.normcase(src) != os.path.normcase(dst):
        shutil.copy2(src, dst)

    pyw = shutil.which("pyw") or os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    pythonw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    launcher = pythonw if os.path.exists(pythonw) else pyw
    cmd = f'"{pyw}" "{dst}" daemon'
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
        winreg.SetValueEx(key, APP_NAME, 0, winreg.REG_SZ, cmd)

    DETACHED_PROCESS = 0x00000008
    CREATE_NEW_PROCESS_GROUP = 0x00000200
    CREATE_BREAKAWAY_FROM_JOB = 0x01000000
    CREATE_NO_WINDOW = 0x08000000
    flags = DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP | CREATE_NO_WINDOW
    try:
        subprocess.Popen(
            [launcher, dst, "daemon"],
            cwd=dst_dir,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=flags | CREATE_BREAKAWAY_FROM_JOB,
            close_fds=True,
        )
    except OSError:
        subprocess.Popen(
            [launcher, dst, "daemon"],
            cwd=dst_dir,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=flags,
            close_fds=True,
        )
    # Wait briefly for hidden window to appear
    for _ in range(30):
        time.sleep(0.1)
        if USER32.FindWindowW(WINDOW_CLASS, APP_NAME):
            break
    running = bool(USER32.FindWindowW(WINDOW_CLASS, APP_NAME))
    print(f"Installed: {dst}")
    print(f"Startup:   HKCU\\{RUN_REG_PATH}\\{APP_NAME} = {cmd}")
    print(f"Daemon:    {'RUNNING' if running else 'NOT DETECTED (check log)'}")
    print(f"Log:       {log_path()}")


def do_uninstall():
    import winreg
    stopped = stop_running_daemon()
    removed_reg = False
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
            winreg.DeleteValue(key, APP_NAME)
            removed_reg = True
    except FileNotFoundError:
        pass
    dst = installed_script_path()
    if os.path.exists(dst):
        os.remove(dst)
    print(f"Daemon stopped:    {stopped}")
    print(f"Startup removed:   {removed_reg}")
    print(f"Script removed:    {not os.path.exists(dst)}")


def do_status():
    import winreg
    hwnd = USER32.FindWindowW(WINDOW_CLASS, APP_NAME)
    reg_val = None
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_READ) as key:
            reg_val, _ = winreg.QueryValueEx(key, APP_NAME)
    except FileNotFoundError:
        pass
    print(f"Daemon running: {bool(hwnd)} (hwnd={hwnd})")
    print(f"Startup entry:  {reg_val or 'not installed'}")
    print(f"Installed file: {installed_script_path()} ({'exists' if os.path.exists(installed_script_path()) else 'missing'})")
    print(f"Log file:       {log_path()}")
    if os.path.exists(log_path()):
        with open(log_path(), "r", encoding="utf-8", errors="replace") as f:
            lines = f.readlines()[-5:]
        print("Recent log:")
        for line in lines:
            print("  " + line.rstrip())
    try:
        with SeirenHID() as dev:
            dump_state(dev)
    except Exception as e:
        print(f"Mic status:     {e}")


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "read"
    if cmd == "daemon":
        run_daemon()
    elif cmd == "install":
        do_install()
    elif cmd == "uninstall":
        do_uninstall()
    elif cmd == "status":
        do_status()
    elif cmd == "read":
        with SeirenHID() as dev:
            dump_state(dev)
    elif cmd == "disable-red":
        old_dir, new_dir, _ = apply_disable_red()
        print(f"GPIO_DIR 0x00C4: 0x{old_dir:02x} -> 0x{new_dir:02x}")
        with SeirenHID() as dev:
            dump_state(dev)
    elif cmd == "enable-red":
        with SeirenHID() as dev:
            cur = dev.read_xdata(REG_GPIO_DIR, 1)[0]
            new = cur | RED_BIT
            dev.write_xdata(REG_GPIO_DIR, [new])
            print(f"GPIO_DIR 0x00C4: 0x{cur:02x} -> 0x{new:02x}")
            dump_state(dev)
    elif cmd == "red-off":
        with SeirenHID() as dev:
            cur = dev.read_xdata(REG_GPIO_OUT, 1)[0]
            new = cur & ~RED_BIT
            dev.write_xdata(REG_GPIO_OUT, [new])
            print(f"GPIO_OUT 0x00C0: 0x{cur:02x} -> 0x{new:02x}")
            dump_state(dev)
    else:
        raise SystemExit(
            f"Unknown command: {cmd} (expected: read, disable-red, enable-red, red-off, daemon, install, uninstall, status)"
        )


if __name__ == "__main__":
    main()
