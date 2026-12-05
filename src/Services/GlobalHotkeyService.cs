using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using VNTranslator.Native;

namespace VNTranslator.Services
{
    public enum HotkeyAction
    {
        ToggleClickThrough,
        TranslateNow,
        ToggleAutoMonitor,
        SelectRegion,
        ToggleOverlayVisibility
    }

    /// <summary>
    /// Reliable global keyboard hook (WH_KEYBOARD_LL) with key-repeat filtering and
    /// debounce deduplication. Unlike RegisterHotKey alone, WH_KEYBOARD_LL never fails
    /// when another app (or Windows debugger for F12) has already registered F8-F12.
    /// </summary>
    public class GlobalHotkeyService : IDisposable
    {
        private const uint VK_CONTROL = 0x11;
        private const uint VK_SHIFT = 0x10;
        private const uint VK_F8 = 0x77;
        private const uint VK_F9 = 0x78;
        private const uint VK_F10 = 0x79;
        private const uint VK_F11 = 0x7A;
        private const uint VK_F12 = 0x7B;
        private const uint VK_L = 0x4C; // Ctrl+Shift+L backup for Click-Through (laptops with Fn-lock)

        private readonly Dispatcher _dispatcher;
        private readonly Win32.LowLevelKeyboardProc _hookProc; // pinned as field to prevent GC
        private readonly HashSet<uint> _heldKeys = new HashSet<uint>();
        private readonly Dictionary<HotkeyAction, DateTime> _lastTriggerUtc = new Dictionary<HotkeyAction, DateTime>();

        private IntPtr _hookHandle = IntPtr.Zero;

        public event EventHandler<HotkeyAction> HotkeyTriggered;

        public bool IsHookActive
        {
            get { return _hookHandle != IntPtr.Zero; }
        }

        public GlobalHotkeyService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _hookProc = HookCallback;
        }

        public bool Start()
        {
            if (_hookHandle != IntPtr.Zero) return true;
            try
            {
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    IntPtr hMod = curModule != null
                        ? Win32.GetModuleHandle(curModule.ModuleName)
                        : Win32.GetModuleHandle(null);
                    _hookHandle = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _hookProc, hMod, 0);
                }
            }
            catch
            {
                _hookHandle = IntPtr.Zero;
            }
            return _hookHandle != IntPtr.Zero;
        }

        public void Stop()
        {
            if (_hookHandle != IntPtr.Zero)
            {
                Win32.UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            _heldKeys.Clear();
        }

        /// <summary>
        /// Deduplicated trigger so both WH_KEYBOARD_LL, RegisterHotKey fallback,
        /// and WPF PreviewKeyDown never double-fire on a single key press.
        /// </summary>
        public void NotifyAction(HotkeyAction action)
        {
            DateTime now = DateTime.UtcNow;
            DateTime last;
            if (_lastTriggerUtc.TryGetValue(action, out last))
            {
                if ((now - last).TotalMilliseconds < 180)
                {
                    return;
                }
            }
            _lastTriggerUtc[action] = now;

            EventHandler<HotkeyAction> handler = HotkeyTriggered;
            if (handler != null)
            {
                if (_dispatcher != null && !_dispatcher.CheckAccess())
                {
                    _dispatcher.BeginInvoke(new Action(delegate { handler(this, action); }));
                }
                else
                {
                    handler(this, action);
                }
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                uint vkCode = (uint)Marshal.ReadInt32(lParam);

                if (msg == Win32.WM_KEYUP || msg == Win32.WM_SYSKEYUP)
                {
                    _heldKeys.Remove(vkCode);
                }
                else if (msg == Win32.WM_KEYDOWN || msg == Win32.WM_SYSKEYDOWN)
                {
                    if (!_heldKeys.Contains(vkCode))
                    {
                        _heldKeys.Add(vkCode);
                        HotkeyAction? matched = MatchHotkey(vkCode);
                        if (matched.HasValue)
                        {
                            HotkeyAction actionToFire = matched.Value;
                            if (_dispatcher != null)
                            {
                                _dispatcher.BeginInvoke(new Action(delegate { NotifyAction(actionToFire); }));
                            }
                            else
                            {
                                NotifyAction(actionToFire);
                            }
                        }
                    }
                }
            }

            return Win32.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private static bool IsKeyDown(uint vk)
        {
            return (Win32.GetAsyncKeyState((int)vk) & 0x8000) != 0;
        }

        private static HotkeyAction? MatchHotkey(uint vkCode)
        {
            switch (vkCode)
            {
                case VK_F8:
                    return HotkeyAction.ToggleClickThrough;
                case VK_F9:
                    return HotkeyAction.TranslateNow;
                case VK_F10:
                    return HotkeyAction.ToggleAutoMonitor;
                case VK_F11:
                    return HotkeyAction.SelectRegion;
                case VK_F12:
                    return HotkeyAction.ToggleOverlayVisibility;
                case VK_L:
                    if (IsKeyDown(VK_CONTROL) && IsKeyDown(VK_SHIFT))
                    {
                        return HotkeyAction.ToggleClickThrough;
                    }
                    return null;
                default:
                    return null;
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
