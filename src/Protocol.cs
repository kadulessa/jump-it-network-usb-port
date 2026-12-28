using System;
using System.Collections.Generic;
using System.IO;

namespace JumpIT
{
    // Estado completo de um controle. Os eixos vão sempre de 0 a 65535.
    public class DeviceState
    {
        public int Slot;                 // número do dispositivo vJoy no PC do simulador (1..16)
        public ushort[] Axes = new ushort[6];
        public uint Buttons;
        public bool HasPov;
        public ushort Pov = 0xFFFF;      // 0..35999, ou 0xFFFF quando solto
    }

    public class StatePacket
    {
        public uint Session;
        public uint Sequence;
        public uint Timestamp;
        public List<DeviceState> Devices = new List<DeviceState>();
    }

    public class AckPacket
    {
        public uint Session;
        public uint Timestamp;           // copiado do pacote de estado, para medir o atraso
        public ushort SlotsOk;           // bit 0 = dispositivo vJoy 1
        public ushort SlotsSeen;
    }

    // Cada pacote leva o estado inteiro: se um se perder, o próximo corrige.
    public static class Protocol
    {
        public const int DefaultPort = 27500;
        private const uint Magic = 0x5449504A; // "JPIT"
        private const byte Version = 1;
        private const byte TypeState = 1;
        private const byte TypeAck = 2;

        public static byte[] Encode(StatePacket p)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            WriteHeader(w, TypeState);
            w.Write(p.Session);
            w.Write(p.Sequence);
            w.Write(p.Timestamp);
            w.Write((byte)p.Devices.Count);
            foreach (var d in p.Devices)
            {
                w.Write((byte)d.Slot);
                w.Write(d.HasPov);
                for (int i = 0; i < 6; i++) w.Write(d.Axes[i]);
                w.Write(d.Buttons);
                w.Write(d.Pov);
            }
            return ms.ToArray();
        }

        public static byte[] Encode(AckPacket a)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            WriteHeader(w, TypeAck);
            w.Write(a.Session);
            w.Write(a.Timestamp);
            w.Write(a.SlotsOk);
            w.Write(a.SlotsSeen);
            return ms.ToArray();
        }

        // Retornam null para qualquer pacote que não seja do app ou esteja incompleto.
        public static StatePacket DecodeState(byte[] data)
        {
            try
            {
                var r = new BinaryReader(new MemoryStream(data));
                if (!ReadHeader(r, TypeState)) return null;
                var p = new StatePacket();
                p.Session = r.ReadUInt32();
                p.Sequence = r.ReadUInt32();
                p.Timestamp = r.ReadUInt32();
                int count = r.ReadByte();
                if (count > 16) return null;
                for (int n = 0; n < count; n++)
                {
                    var d = new DeviceState();
                    d.Slot = r.ReadByte();
                    d.HasPov = r.ReadBoolean();
                    for (int i = 0; i < 6; i++) d.Axes[i] = r.ReadUInt16();
                    d.Buttons = r.ReadUInt32();
                    d.Pov = r.ReadUInt16();
                    if (d.Slot < 1 || d.Slot > 16) return null;
                    p.Devices.Add(d);
                }
                return p;
            }
            catch (EndOfStreamException) { return null; }
        }

        public static AckPacket DecodeAck(byte[] data)
        {
            try
            {
                var r = new BinaryReader(new MemoryStream(data));
                if (!ReadHeader(r, TypeAck)) return null;
                var a = new AckPacket();
                a.Session = r.ReadUInt32();
                a.Timestamp = r.ReadUInt32();
                a.SlotsOk = r.ReadUInt16();
                a.SlotsSeen = r.ReadUInt16();
                return a;
            }
            catch (EndOfStreamException) { return null; }
        }

        private static void WriteHeader(BinaryWriter w, byte type)
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(type);
        }

        private static bool ReadHeader(BinaryReader r, byte type)
        {
            return r.ReadUInt32() == Magic && r.ReadByte() == Version && r.ReadByte() == type;
        }
    }
}
