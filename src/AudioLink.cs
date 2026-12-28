using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace JumpIT
{
    // Voz nos dois sentidos por UDP. Quem informa o IP "liga"; quem deixa vazio aguarda e responde.
    // Todo pacote é assinado com o código de pareamento, e sem ele nada é enviado de volta.
    public class AudioLink : IDisposable
    {
        public const int DefaultPort = 27501;
        private const uint Magic = 0x4155504A;   // "JPUA"
        private const int HeaderBytes = 12;      // magic, sessão, sequência
        private const int SignatureBytes = 8;
        private const int SilenceMs = 3000;

        private readonly IAudioInput microphone;  // null = não envia
        private readonly IAudioOutput speaker;    // null = não reproduz
        private readonly IPEndPoint target;       // null = aguarda o outro PC
        private readonly HMACSHA256 signer;
        private readonly UdpClient udp;
        private readonly uint session = (uint)Guid.NewGuid().GetHashCode();
        private Thread thread;
        private volatile bool running;

        public volatile bool Connected;
        public volatile int SentLevel;            // 0..100, para o medidor da tela
        public volatile int ReceivedLevel;
        public volatile string Error;

        public AudioLink(IAudioInput microphone, IAudioOutput speaker, IPEndPoint target, int localPort, string code)
        {
            this.microphone = microphone;
            this.speaker = speaker;
            this.target = target;
            signer = new HMACSHA256(Encoding.UTF8.GetBytes(code));
            udp = new UdpClient(target == null ? localPort : 0);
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
            IPEndPoint peer = target;
            uint sent = 0, peerSession = 0, received = 0;
            long lastPacket = -SilenceMs, lastSend = 0;
            var frame = new byte[AudioFormat.FrameBytes];
            try
            {
                while (running)
                {
                    bool busy = false;
                    while (udp.Available > 0)
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = udp.Receive(ref from);
                        uint s, sequence;
                        if (!Open(data, out s, out sequence)) continue;
                        if (s == session) continue;   // meu próprio pacote devolvido

                        bool silent = Clock.Ms - lastPacket > SilenceMs;
                        if (s != peerSession && !silent) continue;                       // já há alguém conectado
                        if (s == peerSession && (int)(sequence - received) <= 0) continue; // atrasado ou repetido
                        peerSession = s;
                        received = sequence;
                        lastPacket = Clock.Ms;
                        if (target == null) peer = from;

                        int length = data.Length - HeaderBytes - SignatureBytes;
                        if (length == AudioFormat.FrameBytes)
                        {
                            var audio = new byte[length];
                            Buffer.BlockCopy(data, HeaderBytes, audio, 0, length);
                            ReceivedLevel = Level(audio);
                            if (speaker != null) speaker.Play(audio);
                        }
                        busy = true;
                    }
                    Connected = Clock.Ms - lastPacket <= SilenceMs;
                    if (!Connected) ReceivedLevel = 0;

                    // Quem aguarda só fala depois de ouvir o outro lado com o código certo.
                    bool maySend = peer != null && (target != null || Connected);
                    if (microphone != null)
                    {
                        while (microphone.Read(frame))
                        {
                            SentLevel = Level(frame);
                            if (maySend) { Send(peer, ++sent, frame); lastSend = Clock.Ms; }
                            busy = true;
                        }
                    }
                    // Sem microfone, um pacote vazio mantém a conexão viva.
                    if (maySend && Clock.Ms - lastSend > 200) { Send(peer, ++sent, null); lastSend = Clock.Ms; }
                    if (!busy) Thread.Sleep(2);
                }
            }
            catch (Exception e) { if (running) Error = e.Message; }
            finally { Clock.timeEndPeriod(1); }
        }

        private void Send(IPEndPoint to, uint sequence, byte[] audio)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Magic);
            w.Write(session);
            w.Write(sequence);
            if (audio != null) w.Write(audio);
            byte[] signature = signer.ComputeHash(ms.ToArray());
            w.Write(signature, 0, SignatureBytes);
            byte[] data = ms.ToArray();
            udp.Send(data, data.Length, to);
        }

        private bool Open(byte[] data, out uint s, out uint sequence)
        {
            s = 0; sequence = 0;
            if (data.Length < HeaderBytes + SignatureBytes || BitConverter.ToUInt32(data, 0) != Magic) return false;
            int body = data.Length - SignatureBytes;
            byte[] expected = signer.ComputeHash(data, 0, body);
            for (int i = 0; i < SignatureBytes; i++) if (data[body + i] != expected[i]) return false;
            s = BitConverter.ToUInt32(data, 4);
            sequence = BitConverter.ToUInt32(data, 8);
            return true;
        }

        private static int Level(byte[] audio)
        {
            int peak = 0;
            for (int i = 0; i + 1 < audio.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(audio, i)));
            return Math.Min(100, peak * 100 / 32767);
        }

        public void Dispose()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            udp.Close();
            if (microphone != null) microphone.Dispose();
            if (speaker != null) speaker.Dispose();
            signer.Dispose();
        }
    }
}
