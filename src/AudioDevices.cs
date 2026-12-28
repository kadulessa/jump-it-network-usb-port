using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace JumpIT
{
    public static class AudioFormat
    {
        public const int Rate = 48000;                 // mono, 16 bits
        public const int FrameBytes = Rate / 100 * 2;  // 10 ms
    }

    public interface IAudioInput : IDisposable
    {
        bool Read(byte[] frame);   // false se ainda não há 10 ms gravados
    }

    public interface IAudioOutput : IDisposable
    {
        void Play(byte[] frame);
    }

    // Microfones e saídas pela API de som do Windows (winmm).
    public static class Wave
    {
        public const int DefaultDevice = -1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Format
        {
            public ushort Tag, Channels;
            public uint SamplesPerSec, BytesPerSec;
            public ushort BlockAlign, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Header
        {
            public IntPtr Data;
            public uint Length, Recorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InCaps
        {
            public ushort Mid, Pid;
            public uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public uint Formats;
            public ushort Channels, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OutCaps
        {
            public ushort Mid, Pid;
            public uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public uint Formats;
            public ushort Channels, Reserved;
            public uint Support;
        }

        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint waveInGetDevCapsW(IntPtr id, out InCaps caps, int size);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint waveOutGetDevCapsW(IntPtr id, out OutCaps caps, int size);

        // O índice na lista é o número do dispositivo.
        public static List<string> Inputs()
        {
            var list = new List<string>();
            for (int i = 0; i < waveInGetNumDevs(); i++)
            {
                InCaps c;
                list.Add(waveInGetDevCapsW((IntPtr)i, out c, Marshal.SizeOf(typeof(InCaps))) == 0 ? c.Name : "Microfone " + (i + 1));
            }
            return list;
        }

        public static List<string> Outputs()
        {
            var list = new List<string>();
            for (int i = 0; i < waveOutGetNumDevs(); i++)
            {
                OutCaps c;
                list.Add(waveOutGetDevCapsW((IntPtr)i, out c, Marshal.SizeOf(typeof(OutCaps))) == 0 ? c.Name : "Saída " + (i + 1));
            }
            return list;
        }

        internal static Format PcmFormat()
        {
            return new Format { Tag = 1, Channels = 1, SamplesPerSec = AudioFormat.Rate, BytesPerSec = AudioFormat.Rate * 2, BlockAlign = 2, Bits = 16 };
        }
    }

    // Blocos de 10 ms em memória fixa, que o Windows preenche ou toca.
    internal class Buffers : IDisposable
    {
        public const uint Done = 1;
        public readonly IntPtr[] Headers;
        public static readonly int HeaderSize = Marshal.SizeOf(typeof(Wave.Header));

        public Buffers(int count)
        {
            Headers = new IntPtr[count];
            for (int i = 0; i < count; i++)
            {
                Headers[i] = Marshal.AllocHGlobal(HeaderSize);
                var h = new Wave.Header { Data = Marshal.AllocHGlobal(AudioFormat.FrameBytes), Length = AudioFormat.FrameBytes };
                Marshal.StructureToPtr(h, Headers[i], false);
            }
        }

        public static Wave.Header Get(IntPtr header)
        {
            return (Wave.Header)Marshal.PtrToStructure(header, typeof(Wave.Header));
        }

        public void Dispose()
        {
            foreach (var header in Headers)
            {
                Marshal.FreeHGlobal(Get(header).Data);
                Marshal.FreeHGlobal(header);
            }
        }
    }

    public class Microphone : IAudioInput
    {
        [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr handle, int device, ref Wave.Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr handle);

        private readonly IntPtr handle;
        private readonly Buffers buffers = new Buffers(10);
        private int next;

        public Microphone(int device)
        {
            var format = Wave.PcmFormat();
            if (waveInOpen(out handle, device, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                buffers.Dispose();
                throw new InvalidOperationException("Não consegui abrir o microfone. Confira a permissão de microfone nas Configurações do Windows.");
            }
            foreach (var h in buffers.Headers)
            {
                waveInPrepareHeader(handle, h, Buffers.HeaderSize);
                waveInAddBuffer(handle, h, Buffers.HeaderSize);
            }
            waveInStart(handle);
        }

        public bool Read(byte[] frame)
        {
            IntPtr pointer = buffers.Headers[next];
            var h = Buffers.Get(pointer);
            if ((h.Flags & Buffers.Done) == 0) return false;
            Array.Clear(frame, 0, frame.Length);
            Marshal.Copy(h.Data, frame, 0, (int)Math.Min(h.Recorded, (uint)frame.Length));
            waveInAddBuffer(handle, pointer, Buffers.HeaderSize);
            next = (next + 1) % buffers.Headers.Length;
            return true;
        }

        public void Dispose()
        {
            waveInReset(handle);
            foreach (var h in buffers.Headers) waveInUnprepareHeader(handle, h, Buffers.HeaderSize);
            waveInClose(handle);
            buffers.Dispose();
        }
    }

    public class Speaker : IAudioOutput
    {
        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr handle, int device, ref Wave.Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr handle);

        private const int Cushion = 4;      // 40 ms de folga contra variação da rede
        private const int MaxQueued = 12;   // acima de 120 ms, descarta para o atraso não crescer

        private readonly IntPtr handle;
        private readonly Buffers buffers = new Buffers(16);
        private readonly bool[] queued = new bool[16];
        private readonly byte[] silence = new byte[AudioFormat.FrameBytes];
        private int next;

        public Speaker(int device)
        {
            var format = Wave.PcmFormat();
            if (waveOutOpen(out handle, device, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                buffers.Dispose();
                throw new InvalidOperationException("Não consegui abrir a saída de áudio.");
            }
            foreach (var h in buffers.Headers) waveOutPrepareHeader(handle, h, Buffers.HeaderSize);
        }

        public void Play(byte[] frame)
        {
            int pending = 0;
            for (int i = 0; i < queued.Length; i++)
            {
                if (queued[i] && (Buffers.Get(buffers.Headers[i]).Flags & Buffers.Done) != 0) queued[i] = false;
                if (queued[i]) pending++;
            }
            if (pending >= MaxQueued) return;
            if (pending == 0) for (int i = 0; i < Cushion; i++) Queue(silence);
            Queue(frame);
        }

        private void Queue(byte[] frame)
        {
            if (queued[next]) return;
            IntPtr pointer = buffers.Headers[next];
            Marshal.Copy(frame, 0, Buffers.Get(pointer).Data, AudioFormat.FrameBytes);
            waveOutWrite(handle, pointer, Buffers.HeaderSize);
            queued[next] = true;
            next = (next + 1) % queued.Length;
        }

        public void Dispose()
        {
            waveOutReset(handle);
            foreach (var h in buffers.Headers) waveOutUnprepareHeader(handle, h, Buffers.HeaderSize);
            waveOutClose(handle);
            buffers.Dispose();
        }
    }
}
