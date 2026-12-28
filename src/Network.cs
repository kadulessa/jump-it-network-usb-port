using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace JumpIT
{
    internal static class Clock
    {
        private static readonly Stopwatch watch = Stopwatch.StartNew();
        public static long Ms { get { return watch.ElapsedMilliseconds; } }

        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);
    }

    internal static class Udp
    {
        // No Windows, um "porta inacessível" vindo do outro lado derruba a próxima leitura; isto desliga isso.
        public static void IgnoreReset(UdpClient c)
        {
            c.Client.IOControl(unchecked((int)0x9800000C), new byte[] { 0 }, null);
        }
    }

    // Lê os controles escolhidos e envia o estado a cada 10 ms.
    public class Sender : IDisposable
    {
        private readonly IJoystickSource source;
        private readonly List<Selected> selected = new List<Selected>();
        private readonly IPEndPoint target;
        private readonly UdpClient udp = new UdpClient(0);
        private readonly uint session = (uint)Guid.NewGuid().GetHashCode();
        private Thread thread;
        private volatile bool running;

        private class Selected
        {
            public JoystickInfo Info;
            public int Occurrence;       // diferencia dois controles de mesmo VID:PID
            public bool Connected;
        }

        public volatile int LatencyMs = -1;
        public volatile string Status = "Enviando, sem resposta do PC do simulador ainda.";
        public volatile string Error;

        public Sender(IJoystickSource source, IList<JoystickInfo> devices, IPEndPoint target)
        {
            this.source = source;
            this.target = target;
            var all = source.List();
            foreach (var d in devices)
            {
                int occurrence = all.FindAll(x => x.Key == d.Key && x.Id < d.Id).Count;
                selected.Add(new Selected { Info = d, Occurrence = occurrence, Connected = true });
            }
            Udp.IgnoreReset(udp);
        }

        public void Start()
        {
            running = true;
            thread = new Thread(Loop) { IsBackground = true };
            thread.Start();
        }

        private void Loop()
        {
            Clock.timeBeginPeriod(1);
            uint sequence = 0;
            long lastAck = -10000, lastScan = 0;
            try
            {
                while (running)
                {
                    var packet = new StatePacket { Session = session, Sequence = ++sequence, Timestamp = (uint)Clock.Ms };
                    for (int i = 0; i < selected.Count; i++)
                    {
                        var state = new DeviceState { Slot = i + 1 };
                        selected[i].Connected = selected[i].Connected && source.Read(selected[i].Info, state);
                        if (selected[i].Connected) packet.Devices.Add(state);
                    }
                    if (Clock.Ms - lastScan > 1000 && selected.Exists(s => !s.Connected)) { Rescan(); lastScan = Clock.Ms; }

                    byte[] data = Protocol.Encode(packet);
                    udp.Send(data, data.Length, target);

                    while (udp.Available > 0)
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        var ack = Protocol.DecodeAck(udp.Receive(ref from));
                        if (ack == null || ack.Session != session) continue;
                        lastAck = Clock.Ms;
                        LatencyMs = (int)((uint)Clock.Ms - ack.Timestamp);
                        Status = Describe(ack);
                    }
                    if (Clock.Ms - lastAck > 2000)
                    {
                        LatencyMs = -1;
                        Status = "Enviando, sem resposta do PC do simulador. Confira o IP, a porta e o firewall.";
                    }
                    Thread.Sleep(10);
                }
            }
            catch (Exception e) { if (running) Error = e.Message; }
            finally { Clock.timeEndPeriod(1); }
        }

        private string Describe(AckPacket ack)
        {
            var missing = selected.FindAll(s => !s.Connected);
            if (missing.Count > 0) return "Controle desconectado aqui: " + missing[0].Info.Name;
            if ((ack.SlotsSeen & ~ack.SlotsOk) != 0) return "O PC do simulador respondeu, mas o vJoy dele não está pronto.";
            return "Conectado.";
        }

        private void Rescan()
        {
            var all = source.List();
            foreach (var s in selected)
            {
                if (s.Connected) continue;
                var same = all.FindAll(x => x.Key == s.Info.Key);
                if (same.Count > s.Occurrence) { s.Info = same[s.Occurrence]; s.Connected = true; }
            }
        }

        public void Dispose()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            udp.Close();
        }
    }

    // Recebe o estado e aplica na saída (vJoy).
    public class Receiver : IDisposable
    {
        private const int SilenceMs = 500;       // sem pacotes por esse tempo, solta tudo
        private const int TakeoverMs = 2000;     // só então aceita outro computador

        private readonly IOutput output;
        private readonly UdpClient udp;
        private Thread thread;
        private volatile bool running;
        private readonly Dictionary<int, long> active = new Dictionary<int, long>();
        private readonly SortedDictionary<int, DeviceState> latest = new SortedDictionary<int, DeviceState>();

        // Cópia do que está chegando, para mostrar na tela.
        public List<DeviceState> Snapshot()
        {
            lock (latest) return new List<DeviceState>(latest.Values);
        }

        public volatile string Status = "Aguardando o Cliente...";
        public volatile string Error;

        public Receiver(IOutput output, int port)
        {
            this.output = output;
            udp = new UdpClient(port);
            udp.Client.ReceiveTimeout = 100;
            Udp.IgnoreReset(udp);
        }

        public void Start()
        {
            running = true;
            thread = new Thread(Loop) { IsBackground = true };
            thread.Start();
        }

        private void Loop()
        {
            IPAddress peer = null;
            uint session = 0, sequence = 0;
            long lastPacket = 0, lastAck = 0;
            ushort seen = 0, ok = 0;
            try
            {
                while (running)
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    StatePacket p = null;
                    try { p = Protocol.DecodeState(udp.Receive(ref from)); }
                    catch (SocketException e) { if (e.SocketErrorCode != SocketError.TimedOut) throw; }

                    long now = Clock.Ms;
                    if (p != null && (peer == null || peer.Equals(from.Address) || now - lastPacket > TakeoverMs))
                    {
                        bool fresh = p.Session != session || (int)(p.Sequence - sequence) > 0;
                        if (fresh)
                        {
                            peer = from.Address;
                            session = p.Session;
                            sequence = p.Sequence;
                            lastPacket = now;
                            seen = 0; ok = 0;
                            foreach (var d in p.Devices)
                            {
                                ushort bit = (ushort)(1 << (d.Slot - 1));
                                seen |= bit;
                                if (output.Apply(d)) { ok |= bit; active[d.Slot] = now; lock (latest) latest[d.Slot] = d; }
                            }
                            Status = output.Problem ?? "Recebendo de " + peer + " (" + p.Devices.Count + " controle(s)).";
                            if (now - lastAck >= 200)
                            {
                                byte[] ack = Protocol.Encode(new AckPacket { Session = session, Timestamp = p.Timestamp, SlotsOk = ok, SlotsSeen = seen });
                                udp.Send(ack, ack.Length, from);
                                lastAck = now;
                            }
                        }
                    }

                    foreach (int slot in new List<int>(active.Keys))
                    {
                        if (now - active[slot] <= SilenceMs) continue;
                        output.Neutral(slot);
                        active.Remove(slot);
                        lock (latest) latest.Remove(slot);
                        Status = "Sinal do controle " + slot + " perdido; comandos soltos.";
                    }
                }
            }
            catch (Exception e) { if (running) Error = e.Message; }
            finally { output.Close(); }
        }

        public void Dispose()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            udp.Close();
        }
    }
}
