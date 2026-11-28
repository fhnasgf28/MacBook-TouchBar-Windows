using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DFRContentHost.Interop
{
    public static class MacModelHelper
    {
        public static string GetSystemProductName()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                {
                    if (key != null)
                    {
                        string prod = key.GetValue("SystemProductName") as string;
                        if (!string.IsNullOrWhiteSpace(prod)) return prod.Trim();
                    }
                }
            }
            catch { }
            return "";
        }

        public static bool IsLegacyTouchBarWithoutPhysicalEsc()
        {
            string prodName = GetSystemProductName();
            if (string.IsNullOrEmpty(prodName)) return false;

            // Touch Bar models without physical Esc (Late 2016 - Mid 2019):
            // 13-inch: MacBookPro13,2, MacBookPro14,2, MacBookPro15,2, MacBookPro15,4
            // 15-inch: MacBookPro13,3, MacBookPro14,3, MacBookPro15,1, MacBookPro15,3
            string[] noEscModels = new[]
            {
                "MacBookPro13,2", "MacBookPro13,3",
                "MacBookPro14,2", "MacBookPro14,3",
                "MacBookPro15,1", "MacBookPro15,2", "MacBookPro15,3", "MacBookPro15,4"
            };

            foreach (var m in noEscModels)
            {
                if (string.Equals(prodName, m, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // General prefix check for any 13.*, 14.*, 15.* MacBookPro
            if (prodName.StartsWith("MacBookPro13,", StringComparison.OrdinalIgnoreCase) ||
                prodName.StartsWith("MacBookPro14,", StringComparison.OrdinalIgnoreCase) ||
                prodName.StartsWith("MacBookPro15,", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static bool ShouldShowEsc(string mode)
        {
            if (string.Equals(mode, "AlwaysOn", StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.Equals(mode, "AlwaysOff", StringComparison.OrdinalIgnoreCase))
                return false;

            // Default: "Auto"
            return IsLegacyTouchBarWithoutPhysicalEsc();
        }
    }

    public static class KeyboardInputHelper
    {
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        private const ushort VK_ESCAPE = 0x1B;
        private const ushort SCANCODE_ESCAPE = 0x01;
        private const ushort VK_LMENU = 0xA4;
        private const ushort VK_SPACE = 0x20;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_LSHIFT = 0xA0;
        private const ushort VK_S = 0x53;
        private const ushort VK_SNAPSHOT = 0x2C;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT { public uint uMsg; public ushort wParamL; public ushort wParamH; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        public static void SendEscapeKey()
        {
            try
            {
                ushort scanCode = (ushort)MapVirtualKey(VK_ESCAPE, 0 /* MAPVK_VK_TO_VSC */);
                if (scanCode == 0) scanCode = SCANCODE_ESCAPE;

                INPUT[] inputs = new INPUT[2];

                // 1. Key Down (with ScanCode and Virtual Key)
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = VK_ESCAPE;
                inputs[0].u.ki.wScan = scanCode;
                inputs[0].u.ki.dwFlags = KEYEVENTF_SCANCODE;
                inputs[0].u.ki.time = 0;
                inputs[0].u.ki.dwExtraInfo = IntPtr.Zero;

                // 2. Key Up
                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = VK_ESCAPE;
                inputs[1].u.ki.wScan = scanCode;
                inputs[1].u.ki.dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP;
                inputs[1].u.ki.time = 0;
                inputs[1].u.ki.dwExtraInfo = IntPtr.Zero;

                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }

        public static void SendAltSpace()
        {
            try
            {
                ushort altScan = (ushort)MapVirtualKey(VK_LMENU, 0);
                ushort spaceScan = (ushort)MapVirtualKey(VK_SPACE, 0);

                INPUT[] inputs = new INPUT[4];

                // 1. Left Alt Down
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = VK_LMENU;
                inputs[0].u.ki.wScan = altScan;
                inputs[0].u.ki.dwFlags = 0;

                // 2. Space Down
                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = VK_SPACE;
                inputs[1].u.ki.wScan = spaceScan;
                inputs[1].u.ki.dwFlags = 0;

                // 3. Space Up
                inputs[2].type = INPUT_KEYBOARD;
                inputs[2].u.ki.wVk = VK_SPACE;
                inputs[2].u.ki.wScan = spaceScan;
                inputs[2].u.ki.dwFlags = KEYEVENTF_KEYUP;

                // 4. Left Alt Up
                inputs[3].type = INPUT_KEYBOARD;
                inputs[3].u.ki.wVk = VK_LMENU;
                inputs[3].u.ki.wScan = altScan;
                inputs[3].u.ki.dwFlags = KEYEVENTF_KEYUP;

                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }

        public static void SendWinShiftS()
        {
            try
            {
                ushort winScan = (ushort)MapVirtualKey(VK_LWIN, 0);
                ushort shiftScan = (ushort)MapVirtualKey(VK_LSHIFT, 0);
                ushort sScan = (ushort)MapVirtualKey(VK_S, 0);

                INPUT[] inputs = new INPUT[6];
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = VK_LWIN;
                inputs[0].u.ki.wScan = winScan;
                inputs[0].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY;

                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = VK_LSHIFT;
                inputs[1].u.ki.wScan = shiftScan;
                inputs[1].u.ki.dwFlags = 0;

                inputs[2].type = INPUT_KEYBOARD;
                inputs[2].u.ki.wVk = VK_S;
                inputs[2].u.ki.wScan = sScan;
                inputs[2].u.ki.dwFlags = 0;

                inputs[3].type = INPUT_KEYBOARD;
                inputs[3].u.ki.wVk = VK_S;
                inputs[3].u.ki.wScan = sScan;
                inputs[3].u.ki.dwFlags = KEYEVENTF_KEYUP;

                inputs[4].type = INPUT_KEYBOARD;
                inputs[4].u.ki.wVk = VK_LSHIFT;
                inputs[4].u.ki.wScan = shiftScan;
                inputs[4].u.ki.dwFlags = KEYEVENTF_KEYUP;

                inputs[5].type = INPUT_KEYBOARD;
                inputs[5].u.ki.wVk = VK_LWIN;
                inputs[5].u.ki.wScan = winScan;
                inputs[5].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP;

                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }

        public static void SendWinPrintScreen()
        {
            try
            {
                ushort winScan = (ushort)MapVirtualKey(VK_LWIN, 0);
                ushort prtScan = (ushort)MapVirtualKey(VK_SNAPSHOT, 0);

                INPUT[] inputs = new INPUT[4];
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = VK_LWIN;
                inputs[0].u.ki.wScan = winScan;
                inputs[0].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY;

                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = VK_SNAPSHOT;
                inputs[1].u.ki.wScan = prtScan;
                inputs[1].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY;

                inputs[2].type = INPUT_KEYBOARD;
                inputs[2].u.ki.wVk = VK_SNAPSHOT;
                inputs[2].u.ki.wScan = prtScan;
                inputs[2].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP;

                inputs[3].type = INPUT_KEYBOARD;
                inputs[3].u.ki.wVk = VK_LWIN;
                inputs[3].u.ki.wScan = winScan;
                inputs[3].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP;

                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }
    }
}
