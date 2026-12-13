using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Seiren V3 Mini LED Control")]
[assembly: AssemblyDescription("Disables the red mute LED on the Razer Seiren V3 Mini while keeping the green live LED.")]
[assembly: AssemblyProduct("Seiren V3 Mini LED Control")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace SeirenV3MiniLed
{
    internal static class Native
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1;
        public const uint FILE_SHARE_WRITE = 2;
        public const uint OPEN_EXISTING = 3;
        public const uint DIGCF_PRESENT = 0x02;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;

        public const int WM_CLOSE = 0x0010;
        public const int WM_POWERBROADCAST = 0x0218;
        public const int WM_DEVICECHANGE = 0x0219;
        public const int PBT_APMRESUMECRITICAL = 0x0006;
        public const int PBT_APMRESUMESUSPEND = 0x0007;
        public const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        public const int DBT_DEVICEARRIVAL = 0x8000;
        public const int DBT_DEVTYP_DEVICEINTERFACE = 0x00000005;
        public const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DEV_BROADCAST_HDR
        {
            public uint dbch_size;
            public uint dbch_devicetype;
            public uint dbch_reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEV_BROADCAST_DEVICEINTERFACE
        {
            public uint dbcc_size;
            public uint dbcc_devicetype;
            public uint dbcc_reserved;
            public Guid dbcc_classguid;
            public char dbcc_name;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileW(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition,
            uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_SetOutputReport(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetInputReport(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
            uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetailW(
            IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
            IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
            out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr RegisterDeviceNotificationW(IntPtr hRecipient, IntPtr notificationFilter, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterDeviceNotification(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowW(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }

    internal struct MicState
    {
        public string DevicePath;
        public byte GpioOut;
        public byte GpioIn;
        public byte GpioDir;
        public byte MuteState;
        public bool GreenOn { get { return (GpioOut & 0x10) != 0; } }
        public bool RedOn { get { return (GpioOut & 0x08) != 0; } }
        public bool RedEnabled { get { return (GpioDir & 0x08) != 0; } }
        public bool Muted { get { return MuteState == 1; } }
    }

    internal sealed class SeirenDevice : IDisposable
    {
        public const ushort REG_GPIO_OUT = 0x00C0;   // bit 3 = red LED, bit 4 = green LED
        public const ushort REG_GPIO_IN = 0x00C2;    // bit 0 = tap-to-mute sensor
        public const ushort REG_GPIO_DIR = 0x00C4;   // 1 = output, 0 = input (high-Z); boot default 0xFE
        public const ushort REG_MUTE_STATE = 0xF0BE; // 0 = live, 1 = muted
        public const byte RED_BIT = 0x08;
        private const ushort FORBIDDEN_DFU_REG = 0x00BD;

        public string DevicePath { get; private set; }
        private IntPtr _handle = Native.INVALID_HANDLE_VALUE;
        private int _inLen;
        private int _outLen;

        public static bool IsTargetPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string low = path.ToLowerInvariant();
            return low.Contains("vid_1532") && low.Contains("pid_056a") && low.Contains("mi_02");
        }

        public static string FindDevicePath()
        {
            Guid hidGuid;
            Native.HidD_GetHidGuid(out hidGuid);
            IntPtr hdev = Native.SetupDiGetClassDevsW(
                ref hidGuid, null, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
            if (hdev == IntPtr.Zero || hdev == Native.INVALID_HANDLE_VALUE)
                throw new IOException("SetupDiGetClassDevsW failed (" + Marshal.GetLastWin32Error() + ")");

            try
            {
                uint idx = 0;
                while (true)
                {
                    var iface = new Native.SP_DEVICE_INTERFACE_DATA();
                    iface.cbSize = (uint)Marshal.SizeOf(iface);
                    if (!Native.SetupDiEnumDeviceInterfaces(hdev, IntPtr.Zero, ref hidGuid, idx, ref iface))
                        break;
                    idx++;

                    uint req = 0;
                    Native.SetupDiGetDeviceInterfaceDetailW(hdev, ref iface, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;

                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetailW(hdev, ref iface, buf, req, out req, IntPtr.Zero))
                            continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                        if (IsTargetPath(path))
                            return path;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buf);
                    }
                }
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(hdev);
            }
            return null;
        }

        public SeirenDevice(string path = null)
        {
            DevicePath = path ?? FindDevicePath();
            if (string.IsNullOrEmpty(DevicePath))
                throw new FileNotFoundException("Razer Seiren V3 Mini (VID_1532&PID_056A&MI_02) not found.");

            _handle = Native.CreateFileW(
                DevicePath,
                Native.GENERIC_READ | Native.GENERIC_WRITE,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (_handle == Native.INVALID_HANDLE_VALUE)
                throw new IOException("Failed to open HID device (err=" + Marshal.GetLastWin32Error() + ")");

            IntPtr pp;
            if (!Native.HidD_GetPreparsedData(_handle, out pp))
            {
                Dispose();
                throw new IOException("HidD_GetPreparsedData failed (err=" + Marshal.GetLastWin32Error() + ")");
            }
            try
            {
                Native.HIDP_CAPS caps;
                Native.HidP_GetCaps(pp, out caps);
                _inLen = caps.InputReportByteLength;
                _outLen = caps.OutputReportByteLength;
            }
            finally
            {
                Native.HidD_FreePreparsedData(pp);
            }
        }

        public byte[] ReadXdata(ushort addr, int length)
        {
            if (length < 1 || length > 10)
                throw new ArgumentOutOfRangeException("length");

            byte[] outBuf = new byte[_outLen];
            outBuf[0] = 0x01;
            outBuf[1] = 0x00;
            outBuf[2] = 0xFE;
            outBuf[3] = (byte)length;
            outBuf[4] = (byte)((addr >> 8) & 0xFF);
            outBuf[5] = (byte)(addr & 0xFF);
            if (!Native.HidD_SetOutputReport(_handle, outBuf, (uint)outBuf.Length))
                throw new IOException("HidD_SetOutputReport (read setup) failed (err=" + Marshal.GetLastWin32Error() + ")");

            byte[] inBuf = new byte[_inLen];
            inBuf[0] = 0x01;
            if (!Native.HidD_GetInputReport(_handle, inBuf, (uint)inBuf.Length))
                throw new IOException("HidD_GetInputReport failed (err=" + Marshal.GetLastWin32Error() + ")");

            ushort echoAddr = (ushort)((inBuf[3] << 8) | inBuf[4]);
            if (echoAddr != addr)
                throw new IOException(string.Format("Unexpected XDATA read echo 0x{0:X4} != 0x{1:X4}", echoAddr, addr));

            byte[] res = new byte[length];
            Array.Copy(inBuf, 6, res, 0, length);
            return res;
        }

        public void WriteXdata(ushort addr, params byte[] data)
        {
            if (data == null || data.Length < 1 || data.Length > 12)
                throw new ArgumentOutOfRangeException("data");
            for (int i = 0; i < data.Length; i++)
            {
                if (addr + i == FORBIDDEN_DFU_REG)
                    throw new InvalidOperationException("Refusing to write forbidden DFU register 0x00BD.");
            }

            byte[] outBuf = new byte[_outLen];
            outBuf[0] = 0x01;
            outBuf[1] = (byte)((addr >> 8) & 0xFF);
            outBuf[2] = (byte)(addr & 0xFF);
            outBuf[3] = (byte)data.Length;
            Array.Copy(data, 0, outBuf, 4, data.Length);
            if (!Native.HidD_SetOutputReport(_handle, outBuf, (uint)outBuf.Length))
                throw new IOException("HidD_SetOutputReport (write) failed (err=" + Marshal.GetLastWin32Error() + ")");
        }

        public MicState ReadState()
        {
            byte[] gpio = ReadXdata(REG_GPIO_OUT, 6);
            byte mute = ReadXdata(REG_MUTE_STATE, 1)[0];
            return new MicState
            {
                DevicePath = DevicePath,
                GpioOut = gpio[0],
                GpioIn = gpio[2],
                GpioDir = gpio[4],
                MuteState = mute
            };
        }

        public bool DisableRed(out byte oldDir, out byte newDir)
        {
            oldDir = ReadXdata(REG_GPIO_DIR, 1)[0];
            byte targetDir = (byte)(oldDir & ~RED_BIT);
            bool changed = false;
            if (oldDir != targetDir)
            {
                WriteXdata(REG_GPIO_DIR, targetDir);
                changed = true;
            }
            byte curOut = ReadXdata(REG_GPIO_OUT, 1)[0];
            if ((curOut & RED_BIT) != 0)
            {
                WriteXdata(REG_GPIO_OUT, (byte)(curOut & ~RED_BIT));
                changed = true;
            }
            newDir = ReadXdata(REG_GPIO_DIR, 1)[0];
            return changed;
        }

        public void EnableRed()
        {
            byte oldDir = ReadXdata(REG_GPIO_DIR, 1)[0];
            WriteXdata(REG_GPIO_DIR, (byte)(oldDir | RED_BIT));
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero && _handle != Native.INVALID_HANDLE_VALUE)
            {
                Native.CloseHandle(_handle);
                _handle = Native.INVALID_HANDLE_VALUE;
            }
        }
    }

    internal static class AppConfig
    {
        public const string AppKey = "SeirenV3MiniLed";
        public const string DisplayName = "Seiren V3 Mini LED Control";
        public const string DisplayVersion = "1.0.0";
        public const string Publisher = "Local Utility";
        public const string DaemonWindowTitle = "SeirenV3MiniLedDaemonWindow";
        public const string LegacyPythonWindowClass = "SeirenV3MiniLedDaemonWnd";
        public const string LegacyPythonWindowTitle = "SeirenV3MiniLed";
        public const string MutexName = "Local\\SeirenV3MiniLedDaemonMutex";
        public const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppKey;

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppKey); }
        }

        public static string InstalledExePath
        {
            get { return Path.Combine(InstallDir, AppKey + ".exe"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(InstallDir, "ledctl.log"); }
        }

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(InstallDir);
                string p = LogPath;
                if (File.Exists(p) && new FileInfo(p).Length > 65536)
                {
                    string[] lines = File.ReadAllLines(p);
                    int start = Math.Max(0, lines.Length - 200);
                    string[] tail = new string[lines.Length - start];
                    Array.Copy(lines, start, tail, 0, tail.Length);
                    File.WriteAllLines(p, tail);
                }
                File.AppendAllText(p, string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine));
            }
            catch
            {
            }
        }

        public static IntPtr FindRunningDaemonWindow()
        {
            IntPtr h = Native.FindWindowW(null, DaemonWindowTitle);
            if (h != IntPtr.Zero) return h;
            return Native.FindWindowW(LegacyPythonWindowClass, LegacyPythonWindowTitle);
        }

        public static bool StopRunningDaemon()
        {
            bool stopped = false;
            IntPtr[] targets = new[]
            {
                Native.FindWindowW(null, DaemonWindowTitle),
                Native.FindWindowW(LegacyPythonWindowClass, LegacyPythonWindowTitle)
            };
            foreach (IntPtr h in targets)
            {
                if (h == IntPtr.Zero) continue;
                Native.PostMessageW(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                stopped = true;
            }
            if (!stopped) return false;
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(100);
                if (FindRunningDaemonWindow() == IntPtr.Zero)
                    return true;
            }
            return true;
        }

        public static bool IsStartupRegistered()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
            {
                if (key == null) return false;
                object val = key.GetValue(AppKey);
                return val != null && !string.IsNullOrEmpty(val.ToString());
            }
        }

        public static bool Install()
        {
            StopRunningDaemon();
            Directory.CreateDirectory(InstallDir);

            // Clean up legacy Python script if migrating
            string legacyPyw = Path.Combine(InstallDir, "seiren_led_daemon.pyw");
            try { if (File.Exists(legacyPyw)) File.Delete(legacyPyw); } catch { }

            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            string targetExe = InstalledExePath;
            if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(currentExe, targetExe, true);
            }

            string runCmd = string.Format("\"{0}\" --daemon", targetExe);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegPath))
            {
                key.SetValue(AppKey, runCmd, RegistryValueKind.String);
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
            {
                key.SetValue("DisplayName", DisplayName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", DisplayVersion, RegistryValueKind.String);
                key.SetValue("Publisher", Publisher, RegistryValueKind.String);
                key.SetValue("InstallLocation", InstallDir, RegistryValueKind.String);
                key.SetValue("DisplayIcon", targetExe, RegistryValueKind.String);
                key.SetValue("UninstallString", string.Format("\"{0}\" --uninstall-ui", targetExe), RegistryValueKind.String);
                key.SetValue("QuietUninstallString", string.Format("\"{0}\" --uninstall", targetExe), RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", 64, RegistryValueKind.DWord);
            }

            var psi = new ProcessStartInfo
            {
                FileName = targetExe,
                Arguments = "--daemon",
                WorkingDirectory = InstallDir,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);

            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(100);
                if (Native.FindWindowW(null, DaemonWindowTitle) != IntPtr.Zero)
                    return true;
            }
            return Native.FindWindowW(null, DaemonWindowTitle) != IntPtr.Zero;
        }

        public static void Uninstall(bool restoreRedLed)
        {
            StopRunningDaemon();

            if (restoreRedLed)
            {
                try
                {
                    using (var dev = new SeirenDevice())
                        dev.EnableRed();
                }
                catch { }
            }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
                {
                    if (key != null) key.DeleteValue(AppKey, false);
                }
            }
            catch { }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false);
            }
            catch { }

            string currentExe = Path.GetFullPath(Process.GetCurrentProcess().MainModule.FileName);
            string dir = Path.GetFullPath(InstallDir);
            if (currentExe.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                // Running from inside InstallDir (e.g. from Windows Settings -> Apps -> Uninstall):
                // schedule deletion after this process exits.
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = string.Format("/c ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{0}\"", dir),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            }
            else if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }

    internal sealed class DaemonForm : Form
    {
        private static readonly int[] RetryDelaysMs = new[] { 250, 1000, 3000 };
        private readonly System.Windows.Forms.Timer _timer;
        private IntPtr _devNotifyHandle = IntPtr.Zero;
        private string _reason = "startup";
        private int _step = 0;

        public DaemonForm()
        {
            Text = AppConfig.DaemonWindowTitle;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(0, 0);
            Opacity = 0;

            _timer = new System.Windows.Forms.Timer();
            _timer.Tick += OnTimerTick;

            // Create top-level hidden HWND without showing it (receives WM_DEVICECHANGE & WM_POWERBROADCAST)
            CreateHandle();
            RegisterHidNotifications();
            AppConfig.Log("Daemon started (pid=" + Process.GetCurrentProcess().Id + ")");
            ScheduleApply("startup");
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(false);
        }

        private void RegisterHidNotifications()
        {
            Guid hidGuid;
            Native.HidD_GetHidGuid(out hidGuid);
            var filter = new Native.DEV_BROADCAST_DEVICEINTERFACE
            {
                dbcc_size = (uint)Marshal.SizeOf(typeof(Native.DEV_BROADCAST_DEVICEINTERFACE)),
                dbcc_devicetype = Native.DBT_DEVTYP_DEVICEINTERFACE,
                dbcc_classguid = hidGuid
            };
            IntPtr ptr = Marshal.AllocHGlobal((int)filter.dbcc_size);
            try
            {
                Marshal.StructureToPtr(filter, ptr, false);
                _devNotifyHandle = Native.RegisterDeviceNotificationW(Handle, ptr, Native.DEVICE_NOTIFY_WINDOW_HANDLE);
                if (_devNotifyHandle == IntPtr.Zero)
                    AppConfig.Log("RegisterDeviceNotificationW failed (err=" + Marshal.GetLastWin32Error() + ")");
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private void ScheduleApply(string reason)
        {
            _reason = reason;
            _step = 0;
            _timer.Stop();
            _timer.Interval = RetryDelaysMs[0];
            _timer.Start();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            _timer.Stop();
            try
            {
                byte oldDir, newDir;
                bool changed;
                using (var dev = new SeirenDevice())
                {
                    changed = dev.DisableRed(out oldDir, out newDir);
                }
                if (changed)
                    AppConfig.Log(string.Format("Applied ({0}): GPIO_DIR 0x{1:x2} -> 0x{2:x2}", _reason, oldDir, newDir));
                else if (_step == 0)
                    AppConfig.Log(string.Format("Verified ({0}): GPIO_DIR already 0x{1:x2}", _reason, newDir));

                if (_reason.StartsWith("resume") && _step == 0)
                {
                    _step = 1;
                    _timer.Interval = 2500;
                    _timer.Start();
                }
            }
            catch (Exception ex)
            {
                _step++;
                if (_step < RetryDelaysMs.Length)
                {
                    _timer.Interval = RetryDelaysMs[_step];
                    _timer.Start();
                }
                else
                {
                    AppConfig.Log("Skipped (" + _reason + "): " + ex.Message);
                }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DEVICECHANGE && m.WParam.ToInt64() == Native.DBT_DEVICEARRIVAL && m.LParam != IntPtr.Zero)
            {
                var hdr = (Native.DEV_BROADCAST_HDR)Marshal.PtrToStructure(m.LParam, typeof(Native.DEV_BROADCAST_HDR));
                if (hdr.dbch_devicetype == Native.DBT_DEVTYP_DEVICEINTERFACE)
                {
                    string name = Marshal.PtrToStringUni(IntPtr.Add(m.LParam, 28));
                    if (SeirenDevice.IsTargetPath(name))
                        ScheduleApply("usb-arrival");
                }
            }
            else if (m.Msg == Native.WM_POWERBROADCAST)
            {
                int ev = m.WParam.ToInt32();
                if (ev == Native.PBT_APMRESUMEAUTOMATIC || ev == Native.PBT_APMRESUMESUSPEND || ev == Native.PBT_APMRESUMECRITICAL)
                    ScheduleApply(string.Format("resume-0x{0:x}", ev));
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Stop();
                _timer.Dispose();
            }
            if (_devNotifyHandle != IntPtr.Zero)
            {
                Native.UnregisterDeviceNotification(_devNotifyHandle);
                _devNotifyHandle = IntPtr.Zero;
            }
            AppConfig.Log("Daemon stopped");
            base.Dispose(disposing);
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly Label _lblStatus;
        private readonly Label _lblMic;
        private readonly Button _btnInstall;
        private readonly Button _btnUninstall;
        private readonly Button _btnRefresh;

        public SetupForm()
        {
            Text = AppConfig.DisplayName + " Setup";
            ClientSize = new Size(440, 225);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);

            var lblTitle = new Label
            {
                Text = "Razer Seiren V3 Mini — Disable Red Mute LED",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Location = new Point(16, 14),
                AutoSize = true
            };

            var lblDesc = new Label
            {
                Text = "Keeps the front LED green when live and completely off when muted.\n"
                     + "Zero firmware flashing — runs silently on logon, sleep/wake, and USB reconnect.",
                Location = new Point(16, 42),
                Size = new Size(408, 38)
            };

            _lblStatus = new Label { Location = new Point(16, 92), Size = new Size(408, 22) };
            _lblMic = new Label { Location = new Point(16, 118), Size = new Size(408, 36) };

            _btnInstall = new Button
            {
                Text = "Install && Start",
                Location = new Point(16, 172),
                Size = new Size(135, 34)
            };
            _btnInstall.Click += OnInstallClick;

            _btnUninstall = new Button
            {
                Text = "Uninstall",
                Location = new Point(161, 172),
                Size = new Size(115, 34)
            };
            _btnUninstall.Click += OnUninstallClick;

            _btnRefresh = new Button
            {
                Text = "Refresh",
                Location = new Point(334, 172),
                Size = new Size(90, 34)
            };
            _btnRefresh.Click += delegate { RefreshState(); };

            Controls.AddRange(new Control[] { lblTitle, lblDesc, _lblStatus, _lblMic, _btnInstall, _btnUninstall, _btnRefresh });
            RefreshState();
        }

        private void RefreshState()
        {
            bool running = AppConfig.FindRunningDaemonWindow() != IntPtr.Zero;
            bool installed = File.Exists(AppConfig.InstalledExePath) && AppConfig.IsStartupRegistered();
            _lblStatus.Text = string.Format(
                "Service: {0} | Startup: {1}",
                running ? "Running" : "Stopped",
                installed ? "Installed" : "Not installed");

            _btnInstall.Text = installed ? "Reinstall / Update" : "Install && Start";
            _btnUninstall.Enabled = installed || running;

            try
            {
                using (var dev = new SeirenDevice())
                {
                    MicState st = dev.ReadState();
                    _lblMic.Text = string.Format(
                        "Mic: Connected ({0}) — Red LED: {1} (GPIO_DIR=0x{2:X2})",
                        st.Muted ? "Muted" : "Live",
                        st.RedEnabled ? "Enabled (stock)" : "Disabled (off when muted)",
                        st.GpioDir);
                }
            }
            catch
            {
                _lblMic.Text = "Mic: Not currently detected (will auto-apply when plugged in)";
            }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            try
            {
                bool running = AppConfig.Install();
                Thread.Sleep(400);
                RefreshState();
                MessageBox.Show(
                    running
                        ? "Installed and running in the background.\nYou can uninstall any time from Windows Settings -> Apps or this setup file."
                        : "Installed, but daemon did not confirm startup. Check " + AppConfig.LogPath,
                    AppConfig.DisplayName,
                    MessageBoxButtons.OK,
                    running ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Install failed:\n" + ex.Message, AppConfig.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            try
            {
                AppConfig.Uninstall(true);
                RefreshState();
                MessageBox.Show(
                    "Uninstalled and restored stock red LED behaviour.",
                    AppConfig.DisplayName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Uninstall failed:\n" + ex.Message, AppConfig.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string arg = args.Length > 0 ? args[0].ToLowerInvariant() : "";

            if (arg == "--daemon")
            {
                bool createdNew;
                using (new Mutex(false, AppConfig.MutexName, out createdNew))
                {
                    if (!createdNew) return 0;
                    Application.Run(new DaemonForm());
                }
                return 0;
            }

            if (arg == "--install" || arg == "/s")
            {
                return AppConfig.Install() ? 0 : 1;
            }

            if (arg == "--uninstall")
            {
                AppConfig.Uninstall(true);
                return 0;
            }

            if (arg == "--uninstall-ui")
            {
                Application.EnableVisualStyles();
                var res = MessageBox.Show(
                    "Uninstall " + AppConfig.DisplayName + " and restore the default red mute LED?",
                    AppConfig.DisplayName,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (res == DialogResult.Yes)
                {
                    AppConfig.Uninstall(true);
                    MessageBox.Show("Uninstalled.", AppConfig.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 0;
            }

            if (arg == "--disable-red")
            {
                byte oldDir, newDir;
                using (var dev = new SeirenDevice())
                    dev.DisableRed(out oldDir, out newDir);
                return 0;
            }

            if (arg == "--enable-red")
            {
                using (var dev = new SeirenDevice())
                    dev.EnableRed();
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }
    }
}
