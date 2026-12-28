using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace JumpIT
{
    public interface IOutput
    {
        bool Apply(DeviceState state);   // false se o dispositivo de saída não estiver disponível
        void Neutral(int slot);          // solta botões e volta os eixos ao repouso
        void Close();
        string Problem { get; }
    }

    // Saída para o joystick virtual vJoy (instalado à parte no PC do simulador).
    public class VJoyOutput : IOutput
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibrary(string path);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool vJoyEnabled();
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int GetVJDStatus(uint id);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool AcquireVJD(uint id);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void RelinquishVJD(uint id);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool ResetVJD(uint id);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool SetAxis(int value, uint id, uint axis);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool SetBtn(bool value, uint id, byte button);
        [DllImport("vJoyInterface.dll", CallingConvention = CallingConvention.Cdecl)] private static extern bool SetContPov(uint value, uint id, byte pov);

        // Ordem dos eixos do pacote (X, Y, Z, R, U, V) para os códigos HID do vJoy (X, Y, Z, Rz, Rx, Ry).
        private static readonly uint[] AxisUsage = { 0x30, 0x31, 0x32, 0x35, 0x33, 0x34 };

        private readonly HashSet<uint> acquired = new HashSet<uint>();
        public string Problem { get; private set; }

        private static string DllPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"vJoy\x64\vJoyInterface.dll"); }
        }

        public static bool Installed { get { return File.Exists(DllPath); } }

        // Instalado e com o driver ativo (logo após instalar pode exigir reinicialização).
        public static bool Ready
        {
            get { return Installed && LoadLibrary(DllPath) != IntPtr.Zero && vJoyEnabled(); }
        }

        public static bool DeviceExists(int id)
        {
            return Ready && GetVJDStatus((uint)id) != 3;
        }

        public static VJoyOutput Create()
        {
            string dll = DllPath;
            if (!File.Exists(dll) || LoadLibrary(dll) == IntPtr.Zero)
                throw new InvalidOperationException("O vJoy não está instalado neste PC (não encontrei " + dll + ").");
            if (!vJoyEnabled())
                throw new InvalidOperationException("O vJoy está instalado, mas desativado. Abra o 'Configure vJoy' e ative-o.");
            return new VJoyOutput();
        }

        public bool Apply(DeviceState s)
        {
            uint id = (uint)s.Slot;
            if (!acquired.Contains(id))
            {
                int status = GetVJDStatus(id);   // 0 = já é nosso, 1 = livre, 2 = ocupado, 3 = não existe
                if ((status != 0 && status != 1) || !AcquireVJD(id))
                {
                    Problem = status == 3
                        ? "Crie o dispositivo " + id + " no 'Configure vJoy'."
                        : "O dispositivo vJoy " + id + " está em uso por outro programa.";
                    return false;
                }
                ResetVJD(id);
                acquired.Add(id);
                Problem = null;
            }
            for (int i = 0; i < 6; i++) SetAxis(1 + s.Axes[i] * 32767 / 65535, id, AxisUsage[i]);
            for (int b = 0; b < 32; b++) SetBtn((s.Buttons & (1u << b)) != 0, id, (byte)(b + 1));
            if (s.HasPov) SetContPov(s.Pov == 0xFFFF ? 0xFFFFFFFF : s.Pov, id, 1);
            return true;
        }

        public void Neutral(int slot)
        {
            if (acquired.Contains((uint)slot)) ResetVJD((uint)slot);
        }

        public void Close()
        {
            foreach (uint id in acquired) { ResetVJD(id); RelinquishVJD(id); }
            acquired.Clear();
        }
    }
}
