using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using JumpIT;

internal class FakeSource : IJoystickSource
{
    public volatile bool Present = true;

    public List<JoystickInfo> List()
    {
        var l = new List<JoystickInfo>();
        if (Present)
        {
            l.Add(new JoystickInfo { Id = 0, VendorId = 1, ProductId = 1, Name = "Cambio" });
            l.Add(new JoystickInfo { Id = 1, VendorId = 2, ProductId = 2, Name = "Freio" });
        }
        return l;
    }

    public bool Read(JoystickInfo j, DeviceState s)
    {
        if (!Present) return false;
        if (j.VendorId == 1) s.Buttons = 1u << 4;   // 5ª marcha
        else s.Axes[0] = 40000;                     // freio de mão puxado
        return true;
    }
}

internal class FakeOutput : IOutput
{
    public readonly Dictionary<int, DeviceState> Last = new Dictionary<int, DeviceState>();
    public readonly List<int> Released = new List<int>();
    public bool Closed;
    public string Problem { get { return null; } }
    public bool Apply(DeviceState s) { lock (this) Last[s.Slot] = s; return true; }
    public void Neutral(int slot) { lock (this) Released.Add(slot); }
    public void Close() { Closed = true; }
}

internal class FakeMicrophone : IAudioInput
{
    private readonly short sample;
    private readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
    private long produced;
    public FakeMicrophone(short sample) { this.sample = sample; }
    public bool Read(byte[] frame)
    {
        if (watch.ElapsedMilliseconds / 10 <= produced) return false;
        produced++;
        for (int i = 0; i < frame.Length; i += 2) { frame[i] = (byte)sample; frame[i + 1] = (byte)(sample >> 8); }
        return true;
    }
    public void Dispose() { }
}

internal class FakeSpeaker : IAudioOutput
{
    public volatile int Frames;
    public volatile int Sample;
    public void Play(byte[] frame) { Sample = BitConverter.ToInt16(frame, 0); Frames++; }
    public void Dispose() { }
}

internal static class SelfTest
{
    private static int failures;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "OK    " : "FALHA ") + what);
        if (!ok) failures++;
    }

    private static int Main()
    {
        Check(Protocol.DecodeState(new byte[] { 1, 2, 3 }) == null, "pacote curto é ignorado");
        Check(Protocol.DecodeState(new byte[64]) == null, "pacote estranho é ignorado");

        var source = new FakeSource();
        var output = new FakeOutput();
        using (var receiver = new Receiver(output, 27599))
        using (var sender = new Sender(source, source.List(), new IPEndPoint(IPAddress.Loopback, 27599)))
        {
            receiver.Start();
            sender.Start();
            Thread.Sleep(700);
            lock (output)
            {
                Check(output.Last.ContainsKey(1) && output.Last[1].Buttons == 16u, "botão do câmbio chega no vJoy 1");
                Check(output.Last.ContainsKey(2) && output.Last[2].Axes[0] == 40000, "eixo do freio chega no vJoy 2");
                Check(output.Released.Count == 0, "nada é solto com sinal contínuo");
            }
            Check(sender.Status == "Conectado." && sender.LatencyMs >= 0, "o envio recebe confirmação");

            source.Present = false;
            Thread.Sleep(900);
            lock (output) Check(output.Released.Contains(1) && output.Released.Contains(2), "controle desconectado solta os comandos");

            source.Present = true;
            Thread.Sleep(1500);
            Check(sender.Status == "Conectado.", "reconecta quando o controle volta");
            Check(sender.Error == null && receiver.Error == null, "sem erros de rede");
        }
        Check(output.Closed, "vJoy é liberado ao parar");

        var heardByHost = new FakeSpeaker();
        var heardByClient = new FakeSpeaker();
        var loop = new IPEndPoint(IPAddress.Loopback, 27598);
        using (var waiting = new AudioLink(new FakeMicrophone(1000), heardByHost, null, 27598, "123456"))
        {
            waiting.Start();
            var intruder = new FakeSpeaker();
            using (var wrong = new AudioLink(new FakeMicrophone(5), intruder, loop, 0, "000000"))
            {
                wrong.Start();
                Thread.Sleep(500);
                Check(intruder.Frames == 0 && heardByHost.Frames == 0 && !waiting.Connected, "código errado não ouve nem é ouvido");
            }
            using (var caller = new AudioLink(new FakeMicrophone(2000), heardByClient, loop, 0, "123456"))
            {
                caller.Start();
                Thread.Sleep(1000);
                Check(heardByHost.Frames > 50 && heardByHost.Sample == 2000, "voz do Cliente chega no Host");
                Check(heardByClient.Frames > 50 && heardByClient.Sample == 1000, "voz do Host chega no Cliente");
                Check(waiting.Connected && caller.Connected && waiting.Error == null && caller.Error == null, "áudio conectado sem erros");
            }
        }
        Console.WriteLine(failures == 0 ? "Todos os testes passaram." : failures + " falha(s).");
        return failures;
    }
}
