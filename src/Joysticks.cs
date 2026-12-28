using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JumpIT
{
    public class JoystickInfo
    {
        public uint Id;
        public ushort VendorId;
        public ushort ProductId;
        public string Name;
        public int Buttons;
        public int Axes;

        public string Key { get { return VendorId.ToString("X4") + ":" + ProductId.ToString("X4"); } }

        public override string ToString()
        {
            return Name + "  [" + Key + "]  " + Axes + " eixos, " + Buttons + " botões";
        }

        internal Joysticks.JOYCAPS Caps;

        // Índices 0..5 = X, Y, Z, R, U, V. X e Y sempre existem.
        public bool HasAxis(int i) { return i < 2 || (Caps.wCaps & (1 << (i - 2))) != 0; }
    }

    public interface IJoystickSource
    {
        List<JoystickInfo> List();
        bool Read(JoystickInfo joystick, DeviceState state);
    }

    // Leitura pela API de joystick do Windows (winmm): até 6 eixos, 32 botões e 1 POV.
    public class Joysticks : IJoystickSource
    {
        private const ushort VJoyVendorId = 0x1234;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct JOYCAPS
        {
            public ushort wMid, wPid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax;
            public uint wNumButtons, wPeriodMin, wPeriodMax;
            public uint wRmin, wRmax, wUmin, wUmax, wVmin, wVmax;
            public uint wCaps, wMaxAxes, wNumAxes, wMaxButtons;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szRegKey;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szOEMVxD;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOYINFOEX
        {
            public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos;
            public uint dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
        }

        [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint joyGetDevCapsW(UIntPtr id, out JOYCAPS caps, int size);
        [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref JOYINFOEX info);

        public List<JoystickInfo> List()
        {
            var list = new List<JoystickInfo>();
            uint max = joyGetNumDevs();
            for (uint id = 0; id < max; id++)
            {
                JOYCAPS caps;
                if (joyGetDevCapsW((UIntPtr)id, out caps, Marshal.SizeOf(typeof(JOYCAPS))) != 0) continue;
                var info = NewInfo();
                JOYINFOEX pos = info;
                if (joyGetPosEx(id, ref pos) != 0) continue;       // cadastrado, mas desconectado
                if (caps.wMid == VJoyVendorId) continue;           // evita reenviar o próprio vJoy
                list.Add(new JoystickInfo
                {
                    Id = id,
                    VendorId = caps.wMid,
                    ProductId = caps.wPid,
                    Name = ProductName(id, caps),
                    Buttons = (int)caps.wNumButtons,
                    Axes = (int)caps.wNumAxes,
                    Caps = caps
                });
            }
            return list;
        }

        public bool Read(JoystickInfo joystick, DeviceState state)
        {
            JOYINFOEX p = NewInfo();
            if (joyGetPosEx(joystick.Id, ref p) != 0) return false;
            JOYCAPS c = joystick.Caps;
            state.Axes[0] = Scale(p.dwXpos, c.wXmin, c.wXmax);
            state.Axes[1] = Scale(p.dwYpos, c.wYmin, c.wYmax);
            state.Axes[2] = (c.wCaps & 1) != 0 ? Scale(p.dwZpos, c.wZmin, c.wZmax) : (ushort)0;
            state.Axes[3] = (c.wCaps & 2) != 0 ? Scale(p.dwRpos, c.wRmin, c.wRmax) : (ushort)0;
            state.Axes[4] = (c.wCaps & 4) != 0 ? Scale(p.dwUpos, c.wUmin, c.wUmax) : (ushort)0;
            state.Axes[5] = (c.wCaps & 8) != 0 ? Scale(p.dwVpos, c.wVmin, c.wVmax) : (ushort)0;
            state.Buttons = p.dwButtons;
            state.HasPov = (c.wCaps & 16) != 0;
            state.Pov = state.HasPov && p.dwPOV < 36000 ? (ushort)p.dwPOV : (ushort)0xFFFF;
            return true;
        }

        private static JOYINFOEX NewInfo()
        {
            var p = new JOYINFOEX();
            p.dwSize = (uint)Marshal.SizeOf(typeof(JOYINFOEX));
            p.dwFlags = 0xFF; // JOY_RETURNALL
            return p;
        }

        private static ushort Scale(uint value, uint min, uint max)
        {
            if (max <= min) return 0;
            if (value < min) value = min;
            if (value > max) value = max;
            return (ushort)((ulong)(value - min) * 65535UL / (max - min));
        }

        // szPname costuma ser genérico; o nome real do produto fica no Registro.
        private static string ProductName(uint id, JOYCAPS caps)
        {
            string current = @"System\CurrentControlSet\Control\MediaResources\Joystick\" + caps.szRegKey + @"\CurrentJoystickSettings";
            string oem = @"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\";
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using (var k = root.OpenSubKey(current))
                {
                    if (k == null) continue;
                    var key = k.GetValue("Joystick" + (id + 1) + "OEMName") as string;
                    if (string.IsNullOrEmpty(key)) continue;
                    foreach (RegistryKey r in new[] { Registry.CurrentUser, Registry.LocalMachine })
                    {
                        using (var o = r.OpenSubKey(oem + key))
                        {
                            var name = o == null ? null : o.GetValue("OEMName") as string;
                            if (!string.IsNullOrEmpty(name)) return name;
                        }
                    }
                }
            }
            return caps.szPname;
        }
    }
}
