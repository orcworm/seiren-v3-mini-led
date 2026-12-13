# seiren-v3-mini-led

- [Install](#install)
- [Uninstall](#uninstall)
- [Build from source](#build-from-source)
- [Python CLI](#python-cli)
- [How it works](#how-it-works)

Keeps the front LED on the Razer Seiren V3 Mini green when live and completely off when muted (instead of red).

No firmware is flashed and nothing is written permanently to the mic. A small Windows background process clears the red LED pin's output enable at logon, after sleep/wake and when the mic is replugged.

# Install

Download `SeirenV3MiniLedSetup.exe` from the [latest release](https://github.com/orcworm/seiren-v3-mini-led/releases/latest) and run it. It uses `.NET Framework 4.x`, which is built into Windows 10 and 11, so no extra runtime or admin rights are needed.

Click **Install & Start**. This copies the executable to `%LOCALAPPDATA%\SeirenV3MiniLed\SeirenV3MiniLed.exe`, registers a logon startup entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, adds an entry in Windows Settings -> Apps and starts the background listener.

You can also install silently from a terminal:

```bat
SeirenV3MiniLedSetup.exe --install
```

# Uninstall

Uninstall **Seiren V3 Mini LED Control** from Windows Settings -> Apps, or run `SeirenV3MiniLedSetup.exe` again and click **Uninstall** (or pass `--uninstall`). This stops the background process, restores the red LED and removes the startup entry and `%LOCALAPPDATA%\SeirenV3MiniLed`.

Unplugging and replugging the mic while the listener is stopped also restores the stock red LED.

# Build from source

On Windows (Command Prompt or PowerShell):

```bat
build.bat
```

From WSL:

```bash
./build.sh
```

Both compile `SeirenV3MiniLed.cs` into `SeirenV3MiniLedSetup.exe` using `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.

# Python CLI

`ledctl.py` is a standalone Python version for inspecting or toggling the registers directly on Windows:

```bat
# read-only dump of the GPIO and mute registers
py.exe ledctl.py read

# disable or re-enable the red LED pin
py.exe ledctl.py disable-red
py.exe ledctl.py enable-red
```

# How it works

The Seiren V3 Mini uses a C-Media CM6542 DSP (`VID 0x1532`, `PID 0x056A`, HID interface `MI_02`). Its firmware exposes XDATA register reads and writes over standard HID Report ID `1`.

- `0x00C0` - GPIO output register (bit 4 is green, bit 3 is red)
- `0x00C4` - GPIO direction register (`1` is output, `0` is input), set once at mic boot to `0xFE`

Clearing bit 3 in `0x00C4` (`0xFE` -> `0xF6`) switches the red LED pin to an input while leaving bit 4 (green) as an output. The firmware keeps driving green as normal and red stays off with no flicker.

Logs are written to `%LOCALAPPDATA%\SeirenV3MiniLed\ledctl.log`.
