using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace KenClicker
{
    /// <summary>
    /// Ken's AutoClicker for Minecraft Bedrock Edition
    /// External-only autoclicker with Toggle/Hold modes and block detection
    /// </summary>
    public partial class MainWindow : Window
    {
        // P/Invoke Declarations
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr hdc, int x, int y);

        // INPUT structures for mouse control
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        // Mouse event flags
        public const uint INPUT_MOUSE = 0;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;

        // Variables
        private KeyboardHotkey_Interceptor toggleHotkey = null;
        private KeyboardHotkey_Interceptor ctrlToggleHotkey = null;
        private KeyboardHotkey_Interceptor shiftToggleHotkey = null;
        private KeyboardHook keyboardHook = null;
        private DispatcherTimer autoClickTimer = null;
        private DispatcherTimer statsTimer = null;
        private DispatcherTimer windowCheckTimer = null;

        // State variables
        private bool isEnabled = false;
        private bool isHoldMode = false;
        private bool keyHeldDown = false;

        // Statistics
        private int totalClicks = 0;
        private int sessionSeconds = 0;
        private int peakCps = 0;
        private int currentCps = 0;
        private Random random = new Random();

        // Block Detection
        private bool isBlockDetectionEnabled = true;
        private bool isCurrentlyOnBlock = false;
        private System.Drawing.Color lastBlockColor = System.Drawing.Color.White;
        private int blockBreakClicks = 0;

        public MainWindow()
        {
            InitializeComponent();
            InitializeApplication();
        }

        private void InitializeApplication()
        {
            try
            {
                // Setup notify icon
                NotifyIcon notifyIcon = new NotifyIcon();
                notifyIcon.Visible = true;
                notifyIcon.Text = "Ken's AutoClicker";
                notifyIcon.MouseClick += (s, e) =>
                {
                    this.WindowState = WindowState.Normal;
                    this.Topmost = true;
                    this.Topmost = false;
                };

                // Setup context menu for notify icon
                ContextMenuStrip menu = new ContextMenuStrip();
                menu.Items.Add("Show", null, (s, e) =>
                {
                    this.WindowState = WindowState.Normal;
                    this.Topmost = true;
                    this.Topmost = false;
                });
                menu.Items.Add("About", null, (s, e) =>
                {
                    System.Windows.MessageBox.Show(
                        "Ken's AutoClicker v2.1.0\n\nExternal auto-clicker for Minecraft Bedrock Edition 1.21.22+\n\n" +
                        "Toggle Mode: Press F4 to enable/disable\nHold Mode: Hold F4 to click\n\n" +
                        "Block Detection: Automatically breaks blocks when detected\n\n" +
                        "Made with : by Ken",
                        "About Ken's AutoClicker");
                });
                menu.Items.Add("Quit", null, (s, e) => System.Windows.Application.Current.Shutdown());
                notifyIcon.ContextMenuStrip = menu;

                // Initialize UI elements
                minCpsSlider.ValueChanged += (s, e) =>
                {
                    minCpsValue.Text = ((int)minCpsSlider.Value).ToString();
                    if (maxCpsSlider.Value < minCpsSlider.Value)
                        maxCpsSlider.Value = minCpsSlider.Value;
                };

                maxCpsSlider.ValueChanged += (s, e) =>
                {
                    maxCpsValue.Text = ((int)maxCpsSlider.Value).ToString();
                    if (minCpsSlider.Value > maxCpsSlider.Value)
                        minCpsSlider.Value = maxCpsSlider.Value;
                };

                // Setup buttons
                startButton.Click += (s, e) =>
                {
                    if (!isEnabled && IsMinecraftActive())
                    {
                        StartAutoClicker();
                    }
                };

                stopButton.Click += (s, e) =>
                {
                    if (isEnabled)
                    {
                        StopAutoClicker();
                    }
                };

                // Setup hold mode toggle to control mode
                holdModeToggle.Checked += (s, e) => isHoldMode = true;
                holdModeToggle.Unchecked += (s, e) => isHoldMode = false;
                isHoldMode = (bool)holdModeToggle.IsChecked;

                // Register hotkey for toggle (F4 by default)
                RegisterToggleHotkey();

                // Start window check timer to ensure minecraft.windows.exe is active
                StartWindowCheckTimer();

                // Start stats update timer
                StartStatsTimer();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(string.Format("Error during initialization:\n{0}", ex.Message), "Error");
            }
        }

        private void RegisterToggleHotkey()
        {
            try
            {
                // F4 hotkey for toggle
                toggleHotkey = new KeyboardHotkey_Interceptor(this, 1, ModifierKeyCodes.None, VirtualKeyCodes.F4);
                toggleHotkey.OnPressHotkey += () =>
                {
                    if (!isHoldMode)
                    {
                        // Toggle mode
                        if (!isEnabled)
                        {
                            if (IsMinecraftActive())
                                StartAutoClicker();
                        }
                        else
                        {
                            StopAutoClicker();
                        }
                    }
                };

                // CTRL+F4 hotkey
                ctrlToggleHotkey = new KeyboardHotkey_Interceptor(this, 2, ModifierKeyCodes.Control, VirtualKeyCodes.F4);
                ctrlToggleHotkey.OnPressHotkey += () => toggleHotkey.ForceOnPressHotkeyEvent();

                // SHIFT+F4 hotkey
                shiftToggleHotkey = new KeyboardHotkey_Interceptor(this, 3, ModifierKeyCodes.Shift, VirtualKeyCodes.F4);
                shiftToggleHotkey.OnPressHotkey += () => toggleHotkey.ForceOnPressHotkeyEvent();

                // Hook global keyboard for hold mode
                keyboardHook = new KeyboardHook();
                keyboardHook.KeyDown += (key) =>
                {
                    if (key == Keys.F4 && isHoldMode)
                    {
                        if (!keyHeldDown && !isEnabled && IsMinecraftActive())
                        {
                            keyHeldDown = true;
                            StartAutoClicker();
                        }
                    }
                };

                keyboardHook.KeyUp += (key) =>
                {
                    if (key == Keys.F4 && isHoldMode)
                    {
                        if (keyHeldDown && isEnabled)
                        {
                            keyHeldDown = false;
                            StopAutoClicker();
                        }
                    }
                };
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(string.Format("Error registering hotkey:\n{0}", ex.Message), "Error");
            }
        }

        private void StartAutoClicker()
        {
            if (isEnabled) return;

            isEnabled = true;

            // Stop any existing timer
            if (autoClickTimer != null)
                autoClickTimer.Stop();

            // Calculate random CPS between min and max
            int minCps = (int)minCpsSlider.Value;
            int maxCps = (int)maxCpsSlider.Value;
            currentCps = random.Next(minCps, maxCps + 1);

            if (currentCps > peakCps)
                peakCps = currentCps;

            cpsDisplay.Text = currentCps.ToString();
            cpsDisplay.Foreground = new SolidColorBrush(Color.FromRgb(58, 128, 216));

            // Create new timer with calculated interval
            int interval = (int)(1000f / currentCps);
            autoClickTimer = new DispatcherTimer();
            autoClickTimer.Interval = TimeSpan.FromMilliseconds(interval);
            autoClickTimer.Tick += (s, e) =>
            {
                if (!isEnabled) return;

                // Check if minecraft is still active
                if (!IsMinecraftActive())
                {
                    StopAutoClicker();
                    return;
                }

                // Perform click
                PerformClick();
            };

            autoClickTimer.Start();
        }

        private void StopAutoClicker()
        {
            if (!isEnabled) return;

            isEnabled = false;
            keyHeldDown = false;

            if (autoClickTimer != null)
                autoClickTimer.Stop();

            cpsDisplay.Text = "0";
            cpsDisplay.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(58, 128, 216));
        }

        private void PerformClick()
        {
            try
            {
                // Check if block detection is enabled and if we're on a block
                if (isBlockDetectionEnabled)
                {
                    bool onBlock = DetectBlock();

                    if (onBlock && !isCurrentlyOnBlock)
                    {
                        // Just aimed at a block - do the break sequence
                        isCurrentlyOnBlock = true;
                        blockBreakClicks = 0;
                        BreakBlock();
                    }
                    else if (!onBlock && isCurrentlyOnBlock)
                    {
                        // Left the block - resume normal clicking
                        isCurrentlyOnBlock = false;
                        blockBreakClicks = 0;
                        NormalClick();
                    }
                    else if (onBlock && isCurrentlyOnBlock)
                    {
                        // Still on the same block - continue breaking
                        if (blockBreakClicks < 3)  // Need 2-3 clicks to break most blocks
                        {
                            BreakBlock();
                        }
                    }
                    else if (!onBlock && !isCurrentlyOnBlock)
                    {
                        // Normal clicking in air or on non-breakable surfaces
                        NormalClick();
                    }
                }
                else
                {
                    // Block detection disabled - normal clicking
                    NormalClick();
                }

                UpdateCpsDisplay();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(string.Format("Error performing click:\n{0}", ex.Message), "Error");
                StopAutoClicker();
            }
        }

        private void NormalClick()
        {
            totalClicks++;
            bool useRightClick = (bool)rightClickToggle.IsChecked;

            if (useRightClick)
                SendMouseRightClick();
            else
                SendMouseLeftClick();
        }

        private void BreakBlock()
        {
            totalClicks++;
            blockBreakClicks++;
            bool useRightClick = (bool)rightClickToggle.IsChecked;

            if (useRightClick)
                SendMouseRightClick();
            else
                SendMouseLeftClick();
        }

        private bool DetectBlock()
        {
            try
            {
                // Get the center of the screen (where crosshair is)
                int screenCenterX = (int)(SystemParameters.PrimaryScreenWidth / 2);
                int screenCenterY = (int)(SystemParameters.PrimaryScreenHeight / 2);

                // Get device context
                IntPtr hdc = GetDC(IntPtr.Zero);
                if (hdc == IntPtr.Zero) return false;

                try
                {
                    // Get pixel color at crosshair position
                    uint pixelColor = GetPixel(hdc, screenCenterX, screenCenterY);

                    // Convert to Color
                    System.Drawing.Color currentColor = System.Drawing.Color.FromArgb(
                        (int)(pixelColor & 0x000000FF),        // B
                        (int)((pixelColor & 0x0000FF00) >> 8), // G
                        (int)((pixelColor & 0x00FF0000) >> 16) // R
                    );

                    // Store current color
                    lastBlockColor = currentColor;

                    // Detect block by analyzing color brightness and saturation
                    // Minecraft blocks typically have distinct colors compared to sky/water
                    // Sky is usually bright blue-ish: R:135, G:206, B:235 or similar
                    // Water is cyan-ish or dark blue
                    // Blocks have varied colors but generally are not sky blue

                    int brightness = (currentColor.R + currentColor.G + currentColor.B) / 3;
                    bool isSkyColor = (currentColor.R > 100 && currentColor.G > 150 && currentColor.B > 200);
                    bool isWaterColor = (currentColor.B > currentColor.R && currentColor.B > currentColor.G);

                    // Also check for extreme brightness (sky at horizon)
                    bool isTooLight = brightness > 220;

                    // Block is detected if it's NOT sky, NOT water, and NOT too light
                    bool blockDetected = !isSkyColor && !isWaterColor && !isTooLight && brightness < 200;

                    return blockDetected;
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdc);
                }
            }
            catch
            {
                return false;
            }
        }

        private void SendMouseLeftClick()
        {
            INPUT input_down = new INPUT();
            input_down.type = INPUT_MOUSE;
            input_down.u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;

            INPUT input_up = new INPUT();
            input_up.type = INPUT_MOUSE;
            input_up.u.mi.dwFlags = MOUSEEVENTF_LEFTUP;

            INPUT[] inputs = new INPUT[] { input_down, input_up };
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private void SendMouseRightClick()
        {
            INPUT input_down = new INPUT();
            input_down.type = INPUT_MOUSE;
            input_down.u.mi.dwFlags = MOUSEEVENTF_RIGHTDOWN;

            INPUT input_up = new INPUT();
            input_up.type = INPUT_MOUSE;
            input_up.u.mi.dwFlags = MOUSEEVENTF_RIGHTUP;

            INPUT[] inputs = new INPUT[] { input_down, input_up };
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private void UpdateCpsDisplay()
        {
            // Update CPS display with randomized value between min and max
            if (isEnabled)
            {
                int minCps = (int)minCpsSlider.Value;
                int maxCps = (int)maxCpsSlider.Value;
                int displayCps = random.Next(minCps, maxCps + 1);
                cpsDisplay.Text = displayCps.ToString();
            }
        }

        private void StartStatsTimer()
        {
            statsTimer = new DispatcherTimer();
            statsTimer.Interval = TimeSpan.FromSeconds(1);
            statsTimer.Tick += (s, e) =>
            {
                sessionSeconds++;
                int minutes = sessionSeconds / 60;
                int seconds = sessionSeconds % 60;
                sessionTimeDisplay.Text = string.Format("{0:D2}:{1:D2}", minutes, seconds);
                totalClicksDisplay.Text = totalClicks.ToString("N0");
                peakCpsDisplay.Text = peakCps.ToString();
            };
            statsTimer.Start();
        }

        private void StartWindowCheckTimer()
        {
            windowCheckTimer = new DispatcherTimer();
            windowCheckTimer.Interval = TimeSpan.FromMilliseconds(500);
            windowCheckTimer.Tick += (s, e) =>
            {
                if (!IsMinecraftActive())
                {
                    if (isEnabled)
                        StopAutoClicker();
                }
            };
            windowCheckTimer.Start();
        }

        private bool IsMinecraftActive()
        {
            try
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == IntPtr.Zero) return false;

                int length = GetWindowTextLength(foregroundWindow);
                if (length == 0) return false;

                StringBuilder title = new StringBuilder(length + 1);
                GetWindowText(foregroundWindow, title, title.Capacity);

                string windowTitle = title.ToString();

                // Check for minecraft.windows.exe
                GetWindowThreadProcessId(foregroundWindow, out int processId);
                if (processId > 0)
                {
                    try
                    {
                        Process p = Process.GetProcessById((int)processId);
                        if (p.ProcessName.Contains("minecraft") || windowTitle.Contains("minecraft"))
                            return true;
                    }
                    catch { }
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (autoClickTimer != null)
                autoClickTimer.Stop();
            if (statsTimer != null)
                statsTimer.Stop();
            if (windowCheckTimer != null)
                windowCheckTimer.Stop();

            // Cleanup hotkeys
            if (toggleHotkey != null)
                toggleHotkey.Dispose();
            if (ctrlToggleHotkey != null)
                ctrlToggleHotkey.Dispose();
            if (shiftToggleHotkey != null)
                shiftToggleHotkey.Dispose();
            if (keyboardHook != null)
                keyboardHook.Dispose();

            // Save preferences
            try
            {
                ApplicationPreferences prefs = new ApplicationPreferences();
                prefs.LoadPreferences();
                prefs.windowPositionX = (int)this.Left;
                prefs.windowPositionY = (int)this.Top;
                prefs.ApplyPreferences();
            }
            catch { }
        }

        #region KeyboardHotkey_Interceptor

        [Flags]
        public enum ModifierKeyCodes : uint
        {
            None = 0,
            Alt = 1,
            Control = 2,
            Shift = 4,
            Windows = 8
        }

        public enum VirtualKeyCodes : uint
        {
            F4 = 115,
            TAB = 9,
            CAPS_LOCK = 20,
            PAGE_UP = 33,
            PAGE_DOWN = 34,
            R = 82,
            F = 70,
            A = 65,
            W = 87
        }

        private class KeyboardHotkey_Interceptor : IDisposable
        {
            private WindowInteropHelper host;
            private int identifier;
            private bool isDisposed = false;

            public Window window;
            public ModifierKeyCodes modifier;
            public VirtualKeyCodes key;

            public event Action OnPressHotkey;

            [DllImport("user32.dll")]
            public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

            [DllImport("user32.dll")]
            public static extern bool RegisterHotKey(IntPtr hWnd, int id, ModifierKeyCodes fdModifiers, VirtualKeyCodes vk);

            public KeyboardHotkey_Interceptor(Window window, int id, ModifierKeyCodes modifierCode, VirtualKeyCodes keyCode)
            {
                this.window = window;
                this.modifier = modifierCode;
                this.key = keyCode;

                host = new WindowInteropHelper(this.window);
                identifier = (this.window.GetHashCode() + id);

                RegisterHotKey(host.Handle, identifier, this.modifier, this.key);
                System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage += ProcessMessage;
            }

            void ProcessMessage(ref System.Windows.Interop.MSG msg, ref bool handled)
            {
                if ((msg.message == 786) && (msg.wParam.ToInt32() == identifier) && (OnPressHotkey != null))
                    OnPressHotkey();
            }

            public void ForceOnPressHotkeyEvent()
            {
                if (OnPressHotkey != null)
                    OnPressHotkey();
            }

            public void Dispose()
            {
                if (isDisposed == false)
                {
                    System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage -= ProcessMessage;
                    UnregisterHotKey(host.Handle, identifier);
                    this.window = null;
                    host = null;
                }
                isDisposed = true;
            }
        }

        private class KeyboardHook : IDisposable
        {
            private const int WH_KEYBOARD_LL = 13;
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_KEYUP = 0x0101;

            public event Action<Keys> KeyDown;
            public event Action<Keys> KeyUp;

            private IntPtr hookId = IntPtr.Zero;
            private LowLevelKeyboardProc hookProc;

            private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

            [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

            [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool UnhookWindowsHookEx(IntPtr hhk);

            [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

            [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
            private static extern IntPtr GetModuleHandle(string lpModuleName);

            public KeyboardHook()
            {
                hookProc = HookCallback;
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(curModule.ModuleName), 0);
                }
            }

            private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0)
                {
                    int vkCode = Marshal.ReadInt32(lParam);
                    if (wParam == (IntPtr)WM_KEYDOWN)
                    {
                        if (KeyDown != null) KeyDown((Keys)vkCode);
                    }
                    else if (wParam == (IntPtr)WM_KEYUP)
                    {
                        if (KeyUp != null) KeyUp((Keys)vkCode);
                    }
                }

                return CallNextHookEx(hookId, nCode, wParam, lParam);
            }

            public void Dispose()
            {
                if (hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(hookId);
                    hookId = IntPtr.Zero;
                }
            }
        }

        #endregion
    }
}
