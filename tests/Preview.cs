// Desenha as telas com controles simulados e salva em PNG, para conferir o visual.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using JumpIT;

internal class DemoSource : IJoystickSource
{
    public List<JoystickInfo> List()
    {
        return new List<JoystickInfo>
        {
            new JoystickInfo { Id = 0, VendorId = 0x0079, ProductId = 0x0006, Name = "Câmbio H (exemplo)", Buttons = 12, Axes = 2 },
            new JoystickInfo { Id = 1, VendorId = 0x1A86, ProductId = 0x0001, Name = "Freio de mão (exemplo)", Buttons = 4, Axes = 2 }
        };
    }

    public bool Read(JoystickInfo j, DeviceState s)
    {
        if (j.Id == 0) { s.Buttons = 1u << 2; s.Axes[0] = s.Axes[1] = 32768; }
        else s.Axes[0] = 47000;
        return true;
    }
}

internal static class Preview
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string dir = args[0];
        var form = new MainForm(new DemoSource(), "both", Path.Combine(dir, "preview-config.txt"));
        Shot(form, Path.Combine(dir, "cliente.png"), "0079:0006,1A86:0001");
        Shot(new SetupForm(false), Path.Combine(dir, "instalador.png"), null);
    }

    private static void Shot(Form form, string file, string unused)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        using (var bmp = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(file, ImageFormat.Png);
        }
        form.Hide();
    }
}
