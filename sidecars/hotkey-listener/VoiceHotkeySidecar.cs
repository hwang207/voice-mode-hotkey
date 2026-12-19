using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AntigravityVoiceHotkey
{
    internal sealed class HotkeySpec
    {
        public string Raw { get; set; }
        public uint Modifiers { get; set; }
        public uint VirtualKey { get; set; }
    }

    internal sealed class VoiceButtonMatch
    {
        public AutomationElement Element { get; set; }
        public string Name { get; set; }
        public string ActionKind { get; set; }
        public bool SupportsInvoke { get; set; }
        public IntPtr SourceHwnd { get; set; }
    }

    internal sealed class HotkeyMessageWindow : NativeWindow, IDisposable
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_APP_SHUTDOWN = 0x8001;

        private readonly Action _onHotkey;
        private readonly Action _onShutdown;

        public HotkeyMessageWindow(Action onHotkey, Action onShutdown)
        {
            _onHotkey = onHotkey;
            _onShutdown = onShutdown;
            CreateParams cp = new CreateParams
            {
                Caption = "AntigravityVoiceHotkeyHiddenWindow"
            };
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && _onHotkey != null)
            {
                _onHotkey();
                return;
            }
            if (m.Msg == WM_APP_SHUTDOWN && _onShutdown != null)
            {
                _onShutdown();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }

    internal static class Program
    {
        private const int HOTKEY_ID = 0x4156;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        private const uint WM_GETOBJECT = 0x003D;
        private const int UiaRootObjectId = -25;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        private const string MutexName = @"Local\AntigravityVoiceModeHotkeySidecar";

        private static readonly string[] EndButtonNames = new[]
        {
            "End Voice mode",
            "End voice chat",
            "Stop Voice mode",
            "结束语音模式",
            "结束语音对话"
        };

        private static readonly string[] StartButtonNames = new[]
        {
            "Start Voice mode",
            "Start voice chat",
            "开启语音模式",
            "开始语音对话"
        };

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumChildProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint Msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        private static string _cliHotkeyRaw;
        private static HotkeySpec _hotkey;
        private static int _parentPid;
        private static HotkeyMessageWindow _msgWindow;
        private static IntPtr _winEventHook = IntPtr.Zero;
        private static WinEventDelegate _winEventDelegate;
        private static System.Windows.Forms.Timer _reconcileTimer;
        private static bool _isRegistered;
        private static bool _lastRegisterFailedForCurrentFocus;
        private static IntPtr _lastWokenHwnd = IntPtr.Zero;
        private static int _isToggling;
        private static long _lastToggleUtcTicks;
        private static int _timerTicks;
        private static bool _sawAntigravityProcess;
        private static int _missingProcessChecks;
        private static bool _cleaningUp;
        private static int _shutdownRequested;
        private static Mutex _singleInstanceMutex;

        private static bool _lastCfgExists;
        private static DateTime _lastCfgWriteUtc;
        private static string _lastCfgRaw;

        [STAThread]
        private static int Main(string[] args)
        {
            string hotkeyArg = null;
            bool probeMode = false;
            bool testHotkeyMode = false;
            bool validateHotkeyMode = false;
            bool setHotkeyMode = false;
            bool getHotkeyMode = false;
            bool resetHotkeyMode = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? string.Empty;
                if (a.Equals("--probe", StringComparison.OrdinalIgnoreCase))
                {
                    probeMode = true;
                }
                else if (a.Equals("--get-hotkey", StringComparison.OrdinalIgnoreCase))
                {
                    getHotkeyMode = true;
                }
                else if (a.Equals("--reset-hotkey", StringComparison.OrdinalIgnoreCase))
                {
                    resetHotkeyMode = true;
                }
                else if (a.Equals("--test-hotkey", StringComparison.OrdinalIgnoreCase))
                {
                    testHotkeyMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        hotkeyArg = args[++i];
                    }
                }
                else if (a.Equals("--validate-hotkey", StringComparison.OrdinalIgnoreCase))
                {
                    validateHotkeyMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        hotkeyArg = args[++i];
                    }
                }
                else if (a.Equals("--set-hotkey", StringComparison.OrdinalIgnoreCase))
                {
                    setHotkeyMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        hotkeyArg = args[++i];
                    }
                }
                else if (a.Equals("--hotkey", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    hotkeyArg = args[++i];
                }
                else if (a.StartsWith("--hotkey=", StringComparison.OrdinalIgnoreCase))
                {
                    hotkeyArg = a.Substring("--hotkey=".Length);
                }
                else if (a.Equals("--parent-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int parsedPid;
                    if (int.TryParse(args[++i], out parsedPid) && parsedPid > 0)
                    {
                        _parentPid = parsedPid;
                    }
                }
                else if (a.StartsWith("--parent-pid=", StringComparison.OrdinalIgnoreCase))
                {
                    int parsedPid;
                    if (int.TryParse(a.Substring("--parent-pid=".Length), out parsedPid) && parsedPid > 0)
                    {
                        _parentPid = parsedPid;
                    }
                }
            }

            if (probeMode)
            {
                return RunProbe();
            }

            if (string.IsNullOrWhiteSpace(hotkeyArg) && !setHotkeyMode && !validateHotkeyMode)
            {
                hotkeyArg = Environment.GetEnvironmentVariable("VOICE_HOTKEY");
            }
            if (string.IsNullOrWhiteSpace(hotkeyArg) && !setHotkeyMode && !validateHotkeyMode)
            {
                hotkeyArg = "Ctrl+Alt+V";
            }

            if (getHotkeyMode)
            {
                string effective = ReadEffectiveHotkeyRaw(hotkeyArg);
                Console.Out.WriteLine(effective);
                Console.Out.Flush();
                return 0;
            }

            if (resetHotkeyMode)
            {
                return RunResetHotkey(hotkeyArg);
            }

            if (setHotkeyMode)
            {
                return RunSetHotkey(hotkeyArg);
            }

            string parseError;
            if (!TryParseHotkey(hotkeyArg, out _hotkey, out parseError))
            {
                LogError("Invalid hotkey '" + (hotkeyArg ?? string.Empty) + "': " + parseError);
                return 1;
            }

            _cliHotkeyRaw = _hotkey.Raw;

            if (validateHotkeyMode)
            {
                Log("OK: Hotkey '" + _hotkey.Raw + "' is valid (mods=0x" + _hotkey.Modifiers.ToString("X") + ", vk=0x" + _hotkey.VirtualKey.ToString("X2") + ").");
                return 0;
            }

            if (testHotkeyMode)
            {
                return RunTestHotkey(_hotkey);
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                Log("Another instance of voice-hotkey-sidecar is already running; exiting.");
                return 0;
            }

            try
            {
                return RunDaemon();
            }
            finally
            {
                Cleanup();
                try
                {
                    if (_singleInstanceMutex != null)
                    {
                        _singleInstanceMutex.ReleaseMutex();
                        _singleInstanceMutex.Dispose();
                        _singleInstanceMutex = null;
                    }
                }
                catch
                {
                }
            }
        }

        private static string GetConfigFilePath()
        {
            string dataDir = Environment.GetEnvironmentVariable("ANTIGRAVITY_EXECUTABLE_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(dataDir))
            {
                return Path.Combine(dataDir, "hotkey.cfg");
            }
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(
                userProfile,
                ".gemini",
                "antigravity",
                "sidecar_data",
                "voice-mode-hotkey",
                "hotkey-listener",
                "data",
                "hotkey.cfg");
        }

        private static string ReadStoredHotkeyRaw(out bool exists, out DateTime writeUtc)
        {
            string cfgPath = GetConfigFilePath();
            exists = File.Exists(cfgPath);
            writeUtc = DateTime.MinValue;
            if (!exists)
            {
                return null;
            }

            try
            {
                writeUtc = File.GetLastWriteTimeUtc(cfgPath);
                string[] lines = File.ReadAllLines(cfgPath);
                foreach (string rawLine in lines)
                {
                    string line = (rawLine ?? string.Empty).Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (line.StartsWith("hotkey=", StringComparison.OrdinalIgnoreCase))
                    {
                        return line.Substring("hotkey=".Length).Trim();
                    }
                    if (line.StartsWith("base=", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    return line;
                }
            }
            catch
            {
            }
            return null;
        }

        private static string ReadEffectiveHotkeyRaw(string fallbackRaw)
        {
            bool exists;
            DateTime writeUtc;
            string stored = ReadStoredHotkeyRaw(out exists, out writeUtc);
            if (!string.IsNullOrWhiteSpace(stored))
            {
                HotkeySpec parsed;
                string err;
                if (TryParseHotkey(stored, out parsed, out err))
                {
                    return parsed.Raw;
                }
            }
            return fallbackRaw;
        }

        private static int RunSetHotkey(string raw)
        {
            HotkeySpec spec;
            string err;
            if (!TryParseHotkey(raw, out spec, out err))
            {
                LogError("Invalid hotkey '" + (raw ?? string.Empty) + "': " + err);
                return 1;
            }

            string cfgPath = GetConfigFilePath();
            string dir = Path.GetDirectoryName(cfgPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(cfgPath, spec.Raw + Environment.NewLine, Encoding.UTF8);
            Log("OK: Saved hotkey '" + spec.Raw + "' to " + cfgPath + ". Active sidecar will reload automatically within ~2 seconds.");
            return 0;
        }

        private static int RunResetHotkey(string defaultRaw)
        {
            string cfgPath = GetConfigFilePath();
            try
            {
                if (File.Exists(cfgPath))
                {
                    File.Delete(cfgPath);
                }
            }
            catch (Exception ex)
            {
                LogError("Failed to delete " + cfgPath + ": " + ex.Message);
                return 1;
            }

            Log("OK: Reset hotkey to plugin default '" + defaultRaw + "'. Active sidecar will reload automatically within ~2 seconds.");
            return 0;
        }

        private static void InitializeHotkeyFromConfig()
        {
            bool exists;
            DateTime writeUtc;
            string stored = ReadStoredHotkeyRaw(out exists, out writeUtc);
            _lastCfgExists = exists;
            _lastCfgWriteUtc = writeUtc;
            _lastCfgRaw = stored;

            if (!string.IsNullOrWhiteSpace(stored))
            {
                HotkeySpec parsed;
                string err;
                if (TryParseHotkey(stored, out parsed, out err))
                {
                    _hotkey = parsed;
                    Log("Loaded hotkey override '" + _hotkey.Raw + "' from " + GetConfigFilePath() + ".");
                }
                else
                {
                    LogError("Ignoring invalid hotkey override '" + stored + "': " + err);
                }
            }
        }

        private static void CheckConfigHotReload()
        {
            bool exists;
            DateTime writeUtc;
            string stored = ReadStoredHotkeyRaw(out exists, out writeUtc);

            if (exists == _lastCfgExists &&
                writeUtc == _lastCfgWriteUtc &&
                string.Equals(stored, _lastCfgRaw, StringComparison.Ordinal))
            {
                return;
            }

            _lastCfgExists = exists;
            _lastCfgWriteUtc = writeUtc;
            _lastCfgRaw = stored;

            string targetRaw = !string.IsNullOrWhiteSpace(stored) ? stored : _cliHotkeyRaw;
            HotkeySpec target;
            string err;
            if (!TryParseHotkey(targetRaw, out target, out err))
            {
                LogError("Hot-reload ignored invalid hotkey '" + (targetRaw ?? string.Empty) + "': " + err);
                return;
            }

            if (target.Modifiers == _hotkey.Modifiers &&
                target.VirtualKey == _hotkey.VirtualKey &&
                string.Equals(target.Raw, _hotkey.Raw, StringComparison.Ordinal))
            {
                return;
            }

            UnregisterIfNeeded("reloading hotkey -> " + target.Raw);
            _hotkey = target;
            _lastRegisterFailedForCurrentFocus = false;
            Log("Reloaded hotkey -> '" + _hotkey.Raw + "'.");
            ReconcileForeground(true);
        }

        private static int RunTestHotkey(HotkeySpec spec)
        {
            using (HotkeyMessageWindow win = new HotkeyMessageWindow(null, null))
            {
                bool ok = RegisterHotKey(win.Handle, HOTKEY_ID, spec.Modifiers | MOD_NOREPEAT, spec.VirtualKey);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    LogError("RegisterHotKey failed for '" + spec.Raw + "' (Win32 error " + err + "). It may already be in use by another app.");
                    return 1;
                }
                UnregisterHotKey(win.Handle, HOTKEY_ID);
                Log("OK: Hotkey '" + spec.Raw + "' parsed (mods=0x" + spec.Modifiers.ToString("X") + ", vk=0x" + spec.VirtualKey.ToString("X2") + ") and registered/unregistered cleanly.");
                return 0;
            }
        }

        private static int RunProbe()
        {
            List<IntPtr> windows = FindAntigravityWindows();
            if (windows.Count == 0)
            {
                Log("PROBE: No visible Antigravity main window found.");
                return 2;
            }

            Log("PROBE: Found " + windows.Count + " Antigravity window(s).");
            int exitCode = 3;
            foreach (IntPtr hwnd in windows)
            {
                Log("PROBE: Checking HWND=" + hwnd + " class=" + GetWindowClass(hwnd));
                VoiceButtonMatch match = FindVoiceButtonWithWake(hwnd, true);
                if (match != null)
                {
                    Log(string.Format(
                        "PROBE: FOUND action={0} name='{1}' invokeSupported={2} sourceHwnd={3}",
                        match.ActionKind,
                        match.Name,
                        match.SupportsInvoke,
                        match.SourceHwnd));
                    if (match.SupportsInvoke)
                    {
                        exitCode = 0;
                    }
                }
                else
                {
                    Log("PROBE: No enabled visible Voice mode button found in HWND=" + hwnd + " (message box may contain text or Voice mode is unavailable).");
                }
            }
            return exitCode;
        }

        private static int RunDaemon()
        {
            InitializeHotkeyFromConfig();
            Log("Starting voice-hotkey-sidecar with focus-scoped hotkey '" + _hotkey.Raw + "'.");

            Application.ApplicationExit += (s, e) => Cleanup();
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Cleanup();
            Console.CancelKeyPress += (s, e) =>
            {
                e.Cancel = true;
                RequestShutdown();
            };

            _msgWindow = new HotkeyMessageWindow(OnHotkeyPressed, ShutdownOnUiThread);

            _winEventDelegate = OnWinEvent;
            _winEventHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                WINEVENT_OUTOFCONTEXT);

            if (_winEventHook == IntPtr.Zero)
            {
                Log("Warning: SetWinEventHook failed; relying on timer reconciliation.");
            }

            _reconcileTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            _reconcileTimer.Tick += OnTimerTick;
            _reconcileTimer.Start();

            if (_parentPid > 0)
            {
                StartParentWatcher(_parentPid);
            }

            CheckAntigravityProcessLifetime();
            ReconcileForeground(true);

            Application.Run();
            Log("voice-hotkey-sidecar exited cleanly.");
            return 0;
        }

        private static void StartParentWatcher(int parentPid)
        {
            Thread watcher = new Thread(() =>
            {
                try
                {
                    using (Process parent = Process.GetProcessById(parentPid))
                    {
                        parent.WaitForExit();
                    }
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }
                catch (Exception ex)
                {
                    LogError("Parent watcher error for PID " + parentPid + ": " + ex.Message);
                    return;
                }

                Log("Parent process " + parentPid + " exited; shutting down sidecar.");
                RequestShutdown();
            })
            {
                IsBackground = true
            };
            watcher.Start();
        }

        private static void RequestShutdown()
        {
            if (Interlocked.CompareExchange(ref _shutdownRequested, 1, 0) != 0)
            {
                return;
            }

            HotkeyMessageWindow win = _msgWindow;
            if (win != null && win.Handle != IntPtr.Zero)
            {
                if (!PostMessage(win.Handle, HotkeyMessageWindow.WM_APP_SHUTDOWN, IntPtr.Zero, IntPtr.Zero))
                {
                    Application.ExitThread();
                }
            }
            else
            {
                Application.ExitThread();
            }
        }

        private static void ShutdownOnUiThread()
        {
            Cleanup();
            Application.ExitThread();
        }

        private static void Cleanup()
        {
            if (_cleaningUp)
            {
                return;
            }
            _cleaningUp = true;

            try
            {
                if (_reconcileTimer != null)
                {
                    _reconcileTimer.Stop();
                    _reconcileTimer.Dispose();
                    _reconcileTimer = null;
                }
            }
            catch
            {
            }

            try
            {
                if (_winEventHook != IntPtr.Zero)
                {
                    UnhookWinEvent(_winEventHook);
                    _winEventHook = IntPtr.Zero;
                }
            }
            catch
            {
            }

            UnregisterIfNeeded("shutdown");

            try
            {
                if (_msgWindow != null)
                {
                    _msgWindow.Dispose();
                    _msgWindow = null;
                }
            }
            catch
            {
            }
        }

        private static void OnWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (eventType == EVENT_SYSTEM_FOREGROUND)
            {
                ReconcileForeground(true);
            }
        }

        private static void OnTimerTick(object sender, EventArgs e)
        {
            CheckConfigHotReload();
            ReconcileForeground(false);
            _timerTicks++;
            if (_timerTicks % 2 == 0)
            {
                CheckAntigravityProcessLifetime();
            }
        }

        private static void CheckAntigravityProcessLifetime()
        {
            int count = 0;
            try
            {
                count = Process.GetProcessesByName("Antigravity").Length;
            }
            catch
            {
                return;
            }

            if (count > 0)
            {
                _sawAntigravityProcess = true;
                _missingProcessChecks = 0;
            }
            else if (_sawAntigravityProcess)
            {
                _missingProcessChecks++;
                if (_missingProcessChecks >= 2)
                {
                    Log("Antigravity process exited; shutting down sidecar.");
                    ShutdownOnUiThread();
                }
            }
        }

        private static void ReconcileForeground(bool resetFailedFlagOnFocusChange)
        {
            if (_msgWindow == null || _msgWindow.Handle == IntPtr.Zero || _cleaningUp)
            {
                return;
            }

            IntPtr fg = GetForegroundWindow();
            bool isAgy = IsAntigravityWindow(fg);

            if (isAgy)
            {
                if (!_isRegistered)
                {
                    if (resetFailedFlagOnFocusChange || !_lastRegisterFailedForCurrentFocus)
                    {
                        bool ok = RegisterHotKey(_msgWindow.Handle, HOTKEY_ID, _hotkey.Modifiers | MOD_NOREPEAT, _hotkey.VirtualKey);
                        if (ok)
                        {
                            _isRegistered = true;
                            _lastRegisterFailedForCurrentFocus = false;
                            Log("Hotkey '" + _hotkey.Raw + "' registered (Antigravity focused, HWND=" + fg + ").");
                        }
                        else
                        {
                            int err = Marshal.GetLastWin32Error();
                            _lastRegisterFailedForCurrentFocus = true;
                            LogError("Failed to register hotkey '" + _hotkey.Raw + "' (Win32 error " + err + ").");
                        }
                    }
                }

                if (fg != _lastWokenHwnd)
                {
                    _lastWokenHwnd = fg;
                    IntPtr targetHwnd = fg;
                    Thread wakeThread = new Thread(() => WakeChromiumUia(targetHwnd))
                    {
                        IsBackground = true
                    };
                    wakeThread.SetApartmentState(ApartmentState.MTA);
                    wakeThread.Start();
                }
            }
            else
            {
                _lastRegisterFailedForCurrentFocus = false;
                UnregisterIfNeeded("focus left Antigravity");
            }
        }

        private static void UnregisterIfNeeded(string reason)
        {
            if (!_isRegistered)
            {
                return;
            }
            try
            {
                if (_msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
                {
                    UnregisterHotKey(_msgWindow.Handle, HOTKEY_ID);
                }
            }
            catch
            {
            }
            _isRegistered = false;
            Log("Hotkey '" + _hotkey.Raw + "' unregistered (" + reason + ").");
        }

        private static void OnHotkeyPressed()
        {
            long nowTicks = DateTime.UtcNow.Ticks;
            long lastTicks = Interlocked.Read(ref _lastToggleUtcTicks);
            if (lastTicks != 0 && (nowTicks - lastTicks) < TimeSpan.FromMilliseconds(450).Ticks)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _isToggling, 1, 0) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _lastToggleUtcTicks, nowTicks);
            IntPtr fg = GetForegroundWindow();

            Thread worker = new Thread(() =>
            {
                try
                {
                    ToggleVoiceMode(fg);
                }
                catch (Exception ex)
                {
                    LogError("Toggle error: " + ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref _isToggling, 0);
                }
            })
            {
                IsBackground = true
            };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        private static void ToggleVoiceMode(IntPtr hwnd)
        {
            if (!IsAntigravityWindow(hwnd))
            {
                Log("Ignored hotkey because foreground window is no longer Antigravity.");
                return;
            }

            VoiceButtonMatch match = FindVoiceButtonWithWake(hwnd, false);
            if (match == null)
            {
                Log("Voice mode button not found (message box may contain text or Voice mode is unavailable).");
                return;
            }

            object patternObj;
            if (!match.Element.TryGetCurrentPattern(InvokePattern.Pattern, out patternObj))
            {
                LogError("Found button '" + match.Name + "', but InvokePattern is not supported.");
                return;
            }

            InvokePattern invoke = (InvokePattern)patternObj;
            invoke.Invoke();
            Log("Invoked '" + match.Name + "' (" + match.ActionKind + ").");
        }

        private static VoiceButtonMatch FindVoiceButtonWithWake(IntPtr hwnd, bool alwaysWakeFirst)
        {
            if (alwaysWakeFirst)
            {
                WakeChromiumUia(hwnd);
                Thread.Sleep(250);
            }

            VoiceButtonMatch match = FindVoiceButton(hwnd);
            if (match != null)
            {
                return match;
            }

            if (!alwaysWakeFirst)
            {
                WakeChromiumUia(hwnd);
                Thread.Sleep(250);
                match = FindVoiceButton(hwnd);
            }

            return match;
        }

        private static VoiceButtonMatch FindVoiceButton(IntPtr hwnd)
        {
            VoiceButtonMatch match = SearchElementForVoiceButton(hwnd, hwnd);
            if (match != null)
            {
                return match;
            }

            List<IntPtr> renderWidgets = GetRenderWidgetChildren(hwnd);
            foreach (IntPtr rw in renderWidgets)
            {
                match = SearchElementForVoiceButton(rw, rw);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static VoiceButtonMatch SearchElementForVoiceButton(IntPtr searchHwnd, IntPtr sourceHwnd)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(searchHwnd);
                if (root == null)
                {
                    return null;
                }

                PropertyCondition btnCond = new PropertyCondition(
                    AutomationElement.ControlTypeProperty,
                    ControlType.Button);

                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants, btnCond);
                if (buttons == null || buttons.Count == 0)
                {
                    return null;
                }

                VoiceButtonMatch startCandidate = null;

                foreach (AutomationElement btn in buttons)
                {
                    try
                    {
                        if (!btn.Current.IsEnabled || btn.Current.IsOffscreen)
                        {
                            continue;
                        }

                        string name = (btn.Current.Name ?? string.Empty).Trim();
                        if (name.Length == 0)
                        {
                            continue;
                        }

                        if (MatchesExact(name, EndButtonNames))
                        {
                            object p;
                            bool supportsInvoke = btn.TryGetCurrentPattern(InvokePattern.Pattern, out p);
                            return new VoiceButtonMatch
                            {
                                Element = btn,
                                Name = name,
                                ActionKind = "END",
                                SupportsInvoke = supportsInvoke,
                                SourceHwnd = sourceHwnd
                            };
                        }

                        if (startCandidate == null && MatchesExact(name, StartButtonNames))
                        {
                            object p;
                            bool supportsInvoke = btn.TryGetCurrentPattern(InvokePattern.Pattern, out p);
                            startCandidate = new VoiceButtonMatch
                            {
                                Element = btn,
                                Name = name,
                                ActionKind = "START",
                                SupportsInvoke = supportsInvoke,
                                SourceHwnd = sourceHwnd
                            };
                        }
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                    catch (COMException)
                    {
                    }
                }

                return startCandidate;
            }
            catch (ElementNotAvailableException)
            {
                return null;
            }
            catch (COMException)
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static bool MatchesExact(string value, string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (string.Equals(value, candidates[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void WakeChromiumUia(IntPtr hwnd)
        {
            try
            {
                List<IntPtr> children = GetRenderWidgetChildren(hwnd);
                foreach (IntPtr child in children)
                {
                    IntPtr result;
                    SendMessageTimeout(
                        child,
                        WM_GETOBJECT,
                        IntPtr.Zero,
                        new IntPtr(UiaRootObjectId),
                        SMTO_ABORTIFHUNG,
                        1000,
                        out result);
                }
            }
            catch
            {
            }
        }

        private static List<IntPtr> GetRenderWidgetChildren(IntPtr parent)
        {
            List<IntPtr> result = new List<IntPtr>();
            EnumChildWindows(parent, (child, lParam) =>
            {
                if (string.Equals(GetWindowClass(child), "Chrome_RenderWidgetHostHWND", StringComparison.Ordinal))
                {
                    result.Add(child);
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        private static List<IntPtr> FindAntigravityWindows()
        {
            List<IntPtr> result = new List<IntPtr>();
            EnumWindows((hwnd, lParam) =>
            {
                if (IsWindowVisible(hwnd) && IsAntigravityWindow(hwnd))
                {
                    result.Add(hwnd);
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        private static bool IsAntigravityWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            string cls = GetWindowClass(hwnd);
            if (!cls.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal))
            {
                return false;
            }

            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0)
            {
                return false;
            }

            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return string.Equals(p.ProcessName, "Antigravity", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetWindowClass(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static bool TryParseHotkey(string raw, out HotkeySpec spec, out string error)
        {
            spec = null;
            error = null;

            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "Hotkey string is empty.";
                return false;
            }

            string[] parts = raw.Split('+');
            uint mods = 0;
            uint vk = 0;
            bool hasKey = false;
            bool isStandaloneAllowed = false;

            foreach (string rawPart in parts)
            {
                string token = rawPart.Trim();
                if (token.Length == 0)
                {
                    continue;
                }

                string normalized = token.ToUpperInvariant().Replace(" ", string.Empty);
                if (normalized == "CTRL" || normalized == "CONTROL" ||
                    normalized == "LCTRL" || normalized == "LEFTCTRL" ||
                    normalized == "RCTRL" || normalized == "RIGHTCTRL" ||
                    normalized == "LEFTCONTROL" || normalized == "RIGHTCONTROL")
                {
                    mods |= MOD_CONTROL;
                }
                else if (normalized == "ALT" ||
                         normalized == "LALT" || normalized == "LEFTALT" ||
                         normalized == "RALT" || normalized == "RIGHTALT")
                {
                    mods |= MOD_ALT;
                }
                else if (normalized == "SHIFT" ||
                         normalized == "LSHIFT" || normalized == "LEFTSHIFT" ||
                         normalized == "RSHIFT" || normalized == "RIGHTSHIFT")
                {
                    mods |= MOD_SHIFT;
                }
                else if (normalized == "WIN" || normalized == "META" ||
                         normalized == "LWIN" || normalized == "LEFTWIN" ||
                         normalized == "RWIN" || normalized == "RIGHTWIN" ||
                         normalized == "WINDOWS")
                {
                    mods |= MOD_WIN;
                }
                else
                {
                    if (hasKey)
                    {
                        error = "Multiple non-modifier keys specified (found '" + token + "').";
                        return false;
                    }

                    if (!TryParseVirtualKey(normalized, out vk, out isStandaloneAllowed))
                    {
                        error = "Unsupported key token '" + token + "'.";
                        return false;
                    }
                    hasKey = true;
                }
            }

            if (!hasKey)
            {
                error = "No main key specified (only modifiers found).";
                return false;
            }

            if (mods == 0 && !isStandaloneAllowed)
            {
                error = "Non-function keys require at least one modifier (Ctrl, Alt, Shift, or Win).";
                return false;
            }

            spec = new HotkeySpec
            {
                Raw = raw.Trim(),
                Modifiers = mods,
                VirtualKey = vk
            };
            return true;
        }

        private static bool TryParseVirtualKey(string normalized, out uint vk, out bool isStandaloneAllowed)
        {
            vk = 0;
            isStandaloneAllowed = false;

            if (normalized.Length == 1)
            {
                char c = normalized[0];
                if (c >= 'A' && c <= 'Z')
                {
                    vk = (uint)c;
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    vk = (uint)c;
                    return true;
                }
                if (c == '`')
                {
                    vk = 0xC0;
                    return true;
                }
                if (c == '-')
                {
                    vk = 0xBD;
                    return true;
                }
                if (c == '=')
                {
                    vk = 0xBB;
                    return true;
                }
            }

            if (normalized.StartsWith("F", StringComparison.Ordinal) && normalized.Length >= 2)
            {
                int fn;
                if (int.TryParse(normalized.Substring(1), out fn) && fn >= 1 && fn <= 24)
                {
                    vk = (uint)(0x70 + (fn - 1));
                    isStandaloneAllowed = true;
                    return true;
                }
            }

            switch (normalized)
            {
                case "SPACE":
                    vk = 0x20;
                    return true;
                case "TAB":
                    vk = 0x09;
                    return true;
                case "ENTER":
                case "RETURN":
                    vk = 0x0D;
                    return true;
                case "BACKTICK":
                case "OEM3":
                    vk = 0xC0;
                    return true;
                case "MINUS":
                    vk = 0xBD;
                    return true;
                case "PLUS":
                case "EQUAL":
                    vk = 0xBB;
                    return true;
                case "PAUSE":
                    vk = 0x13;
                    isStandaloneAllowed = true;
                    return true;
                case "SCROLLLOCK":
                case "SCROLL":
                    vk = 0x91;
                    isStandaloneAllowed = true;
                    return true;
                case "INSERT":
                case "INS":
                    vk = 0x2D;
                    isStandaloneAllowed = true;
                    return true;
                default:
                    return false;
            }
        }

        private static void Log(string msg)
        {
            try
            {
                Console.Out.WriteLine("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + msg);
                Console.Out.Flush();
            }
            catch
            {
            }
        }

        private static void LogError(string msg)
        {
            try
            {
                Console.Error.WriteLine("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] ERROR: " + msg);
                Console.Error.Flush();
            }
            catch
            {
            }
        }
    }
}
