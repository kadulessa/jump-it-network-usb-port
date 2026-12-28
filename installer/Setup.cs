using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Instalador do Jump IT Network USB Port")]
[assembly: AssemblyProduct("Jump IT Network USB Port")]
[assembly: AssemblyCompany("Jump IT")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace JumpIT
{
    internal static class Install
    {
        public const string AppName = "Jump IT Network USB Port";
        private const string ExeName = "JumpITUSB.exe";
        private const string RuleName = "Jump IT USB (Host)";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\JumpITUSB";

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Jump IT USB"); }
        }

        private static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName + ".lnk"); }
        }

        private static string DesktopLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk"); }
        }

        public static string InstalledRole
        {
            get
            {
                string file = Path.Combine(Folder, "role.txt");
                return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            }
        }

        public static bool AppRunning
        {
            get { return Process.GetProcessesByName("JumpITUSB").Length > 0; }
        }

        // Devolve um aviso (ou null) quando algo não essencial falhar.
        public static string Run(string role, bool desktop)
        {
            Directory.CreateDirectory(Folder);
            string exe = Path.Combine(Folder, ExeName);
            Extract(ExeName, exe);
            Extract("vJoy-LICENSE.txt", Path.Combine(Folder, "vJoy-LICENSE.txt"));
            File.WriteAllText(Path.Combine(Folder, "role.txt"), role);
            string uninstaller = Path.Combine(Folder, "Uninstall.exe");
            if (!string.Equals(Application.ExecutablePath, uninstaller, StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, uninstaller, true);

            Shortcut(StartMenuLink, exe);
            if (desktop) Shortcut(DesktopLink, exe); else File.Delete(DesktopLink);

            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", "1.0.0");
                key.SetValue("Publisher", "Jump IT");
                key.SetValue("DisplayIcon", exe);
                key.SetValue("InstallLocation", Folder);
                key.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            Firewall("delete rule name=\"" + RuleName + "\"");
            if (role == "client") return null;
            // Libera a porta só para a rede local e para a faixa de IPs do Tailscale.
            bool ok = Firewall("add rule name=\"" + RuleName + "\" dir=in action=allow protocol=UDP program=\"" + exe +
                               "\" remoteip=localsubnet,100.64.0.0/10 profile=any");
            return ok ? null : "Não consegui criar a regra no firewall. Permita o app quando o Windows perguntar.";
        }

        public enum RestoreResult { Created, RecentExists, Failed }

        // Cria um ponto de restauração do Windows. O Windows só grava um novo a cada 24 h,
        // por isso conferimos se o número do último ponto realmente mudou.
        public static RestoreResult CreateRestorePoint()
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\default");
                using (var restore = new ManagementClass(scope, new ManagementPath("SystemRestore"), new ObjectGetOptions()))
                {
                    uint before = LastRestorePoint(restore);
                    // 10 = instalação de driver; 100 = início de alteração do sistema.
                    object code = restore.InvokeMethod("CreateRestorePoint", new object[] { "Antes de instalar " + AppName, 10, 100 });
                    if (Convert.ToInt32(code) != 0) return RestoreResult.Failed;
                    return LastRestorePoint(restore) > before ? RestoreResult.Created : RestoreResult.RecentExists;
                }
            }
            catch (ManagementException) { return RestoreResult.Failed; }
            catch (System.Runtime.InteropServices.COMException) { return RestoreResult.Failed; }
        }

        private static uint LastRestorePoint(ManagementClass restore)
        {
            uint last = 0;
            foreach (ManagementBaseObject point in restore.GetInstances())
                using (point) last = Math.Max(last, Convert.ToUInt32(point["SequenceNumber"]));
            return last;
        }

        private const int VJoyDevices = 3;

        // Instala o vJoy embutido (se faltar) e cria os dispositivos. Devolve um aviso ou null.
        public static string SetupVJoy()
        {
            bool fresh = !VJoyOutput.Installed;
            if (fresh)
            {
                // Extraído dentro de Arquivos de Programas, onde só administradores escrevem.
                string package = Path.Combine(Folder, "vJoySetup.exe");
                Extract("vJoySetup.exe", package);
                try
                {
                    int code = Wait(package, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART");
                    if (code != 0 || !VJoyOutput.Installed)
                        return "O vJoy não foi instalado (código " + code + "). Reinicie o Windows e rode este instalador de novo.";
                }
                finally { File.Delete(package); }
            }

            string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"vJoy\x64\vJoyConfig.exe");
            if (!File.Exists(config)) return "vJoy instalado, mas crie os dispositivos no 'Configure vJoy'.";
            bool failed = false;
            for (int id = 1; id <= VJoyDevices; id++)
            {
                // Se o vJoy já existia, não sobrescreve dispositivos que o usuário configurou.
                if (!fresh && VJoyOutput.DeviceExists(id)) continue;
                failed |= Wait(config, id + " -f -a x y z rx ry rz -b 32 -p 1") != 0;
            }
            if (failed || !VJoyOutput.Ready) return "Instalado. Reinicie o Windows e confira o 'Configure vJoy'.";
            return null;
        }

        private static void Extract(string resourceName, string path)
        {
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            using (var file = File.Create(path)) resource.CopyTo(file);
        }

        private static int Wait(string program, string arguments)
        {
            using (var p = Process.Start(new ProcessStartInfo(program, arguments) { CreateNoWindow = true, UseShellExecute = false }))
            {
                if (!p.WaitForExit(10 * 60 * 1000)) return -1;
                return p.ExitCode;
            }
        }

        public static void Uninstall()
        {
            Firewall("delete rule name=\"" + RuleName + "\"");
            File.Delete(StartMenuLink);
            File.Delete(DesktopLink);
            File.Delete(Path.Combine(Folder, ExeName));
            File.Delete(Path.Combine(Folder, "role.txt"));
            File.Delete(Path.Combine(Folder, "vJoy-LICENSE.txt"));
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                root.DeleteSubKeyTree(UninstallKey, false);
        }

        // O desinstalador não pode apagar a si mesmo enquanto roda; agenda a remoção para depois de fechar.
        public static void RemoveSelfLater()
        {
            string self = Path.Combine(Folder, "Uninstall.exe");
            if (!File.Exists(self)) return;
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 >nul & del \"" + self + "\" & rmdir \"" + Folder + "\"")
            {
                CreateNoWindow = true, UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System)
            });
        }

        private static bool Firewall(string arguments)
        {
            var netsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "netsh.exe");
            using (var p = Process.Start(new ProcessStartInfo(netsh, "advfirewall firewall " + arguments) { CreateNoWindow = true, UseShellExecute = false }))
            {
                p.WaitForExit();
                return p.ExitCode == 0;
            }
        }

        private static void Shortcut(string link, string target)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
            Type t = shortcut.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(target) });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
    }

    public class SetupForm : Form
    {
        private readonly OptionCard client = new OptionCard { Text = "Cliente", Detail = "PC onde os controles estão ligados (câmbio, freio de mão...)." };
        private readonly OptionCard host = new OptionCard { Text = "Host", Detail = "PC que roda o simulador. Inclui o joystick virtual vJoy e libera o firewall." };
        private readonly CheckBox desktop = new CheckBox { Text = "Criar atalho na área de trabalho", Checked = true, AutoSize = true };
        private readonly CheckBox restorePoint = new CheckBox { Text = "Criar ponto de restauração do Windows antes de instalar (recomendado)", AutoSize = true };
        private readonly FlatButton action = new FlatButton { Primary = true };
        private readonly FlatButton cancel = new FlatButton { Text = "Cancelar" };
        private readonly StatusLine status = new StatusLine();
        private readonly bool uninstall;
        private bool done;
        private bool busy;

        public SetupForm(bool uninstall)
        {
            this.uninstall = uninstall;
            Text = (uninstall ? "Desinstalar " : "Instalar ") + Install.AppName;
            Font = Theme.Font(9.5f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            ClientSize = new Size(Theme.S(560), Theme.S(uninstall ? 250 : 420));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (ArgumentException) { }

            int width = Theme.S(512), left = Theme.S(24);
            if (!uninstall)
            {
                client.SetBounds(left, Theme.S(96), Theme.S(250), Theme.S(110));
                host.SetBounds(left + Theme.S(262), Theme.S(96), Theme.S(250), Theme.S(110));
                string role = Install.InstalledRole;
                client.Checked = role != "host";
                host.Checked = role != "client";
                client.CheckedChanged += delegate { Validate2(); };
                restorePoint.Checked = host.Checked;
                host.CheckedChanged += delegate { restorePoint.Checked = host.Checked; Validate2(); };
                desktop.Location = new Point(left, Theme.S(224));
                restorePoint.Location = new Point(left, Theme.S(250));
                Controls.Add(restorePoint);
                var folder = new Label { Text = "Pasta: " + Install.Folder, ForeColor = Theme.Muted, AutoSize = true, Location = new Point(left, Theme.S(282)) };
                Controls.AddRange(new Control[] { client, host, desktop, folder });
            }

            status.SetBounds(left, ClientSize.Height - Theme.S(112), width, Theme.S(44));
            action.SetBounds(ClientSize.Width - Theme.S(174), ClientSize.Height - Theme.S(58), Theme.S(150), Theme.S(38));
            cancel.SetBounds(ClientSize.Width - Theme.S(334), ClientSize.Height - Theme.S(58), Theme.S(150), Theme.S(38));
            action.Text = uninstall ? "Desinstalar" : (Install.InstalledRole == null ? "Instalar" : "Atualizar");
            status.Set(uninstall ? "O app e os atalhos serão removidos. O vJoy permanece." : "Escolha o que instalar neste computador.", Theme.Muted);
            action.Click += delegate { Execute(); };
            cancel.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { status, action, cancel });
            AcceptButton = action;
            CancelButton = cancel;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.Logo(e.Graphics, new Rectangle(Theme.S(24), Theme.S(24), Theme.S(48), Theme.S(48)));
            using (var big = Theme.Font(15f, FontStyle.Bold))
                Theme.Write(e.Graphics, Install.AppName, big, Theme.Text, new Rectangle(Theme.S(86), Theme.S(22), Theme.S(460), Theme.S(30)));
            using (var small = Theme.Font(9f))
                Theme.Write(e.Graphics, "Seus controles de um PC para outro, pela rede.", small, Theme.Muted, new Rectangle(Theme.S(88), Theme.S(52), Theme.S(450), Theme.S(22)));
        }

        private void Validate2()
        {
            action.Enabled = client.Checked || host.Checked;
            if (action.Enabled) status.Set("Escolha o que instalar neste computador.", Theme.Muted);
            else status.Set("Marque Cliente, Host ou os dois.", Theme.Warn);
        }

        private void Execute()
        {
            if (done)
            {
                if (!uninstall) OpenApp();
                Close();
                return;
            }
            if (Install.AppRunning) { status.Set("Feche o Jump IT (veja também a bandeja) e tente de novo.", Theme.Warn); return; }
            bool wantsHost = !uninstall && host.Checked;
            string role = client.Checked && host.Checked ? "both" : (host.Checked ? "host" : "client");
            bool shortcut = desktop.Checked;
            bool wantsRestore = !uninstall && restorePoint.Checked;
            SetBusy(true);
            status.Set(wantsRestore ? "Criando o ponto de restauração..." : (wantsHost ? "Instalando... o vJoy pode levar alguns minutos." : "Aguarde..."), Theme.Accent);

            var worker = new Thread(delegate()
            {
                string warning = null;
                Exception error = null;
                try
                {
                    if (uninstall) Install.Uninstall();
                    else
                    {
                        string note = null;
                        if (wantsRestore)
                        {
                            var result = Install.CreateRestorePoint();
                            if (result == Install.RestoreResult.Failed && !ContinueWithoutRestorePoint())
                            {
                                BeginInvoke((MethodInvoker)Cancelled);
                                return;
                            }
                            if (result == Install.RestoreResult.RecentExists)
                                note = "Instalado. O Windows não criou outro ponto de restauração: já há um das últimas 24 h.";
                            BeginInvoke((MethodInvoker)delegate
                            {
                                status.Set(wantsHost ? "Instalando... o vJoy pode levar alguns minutos." : "Instalando...", Theme.Accent);
                            });
                        }
                        warning = Install.Run(role, shortcut);
                        if (wantsHost) warning = Install.SetupVJoy() ?? warning;
                        warning = warning ?? note;
                    }
                }
                catch (Exception e) { error = e; }
                BeginInvoke((MethodInvoker)delegate { Finish(warning, error); });
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        // Chamado pela thread de instalação; a pergunta aparece na thread da janela.
        private bool ContinueWithoutRestorePoint()
        {
            return (bool)Invoke((Func<bool>)delegate
            {
                var answer = MessageBox.Show(this,
                    "Não foi possível criar o ponto de restauração. A Proteção do Sistema pode estar desativada.\n\n" +
                    "Deseja instalar mesmo assim?\n\n" +
                    "Escolha \"Não\" para cancelar e abrir a tela de Proteção do Sistema, onde é possível ativá-la.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Yes) return true;
                Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "SystemPropertiesProtection.exe"));
                return false;
            });
        }

        private void Cancelled()
        {
            SetBusy(false);
            status.Set("Nada foi instalado. Ative a proteção do disco C: e clique em Instalar.", Theme.Warn);
        }

        private void SetBusy(bool on)
        {
            busy = on;
            action.Enabled = cancel.Enabled = client.Enabled = host.Enabled = desktop.Enabled = restorePoint.Enabled = !on;
        }

        private void Finish(string warning, Exception error)
        {
            SetBusy(false);
            if (error != null) { status.Set("Falhou: " + error.Message, Theme.Bad); return; }
            done = true;
            client.Enabled = host.Enabled = desktop.Enabled = restorePoint.Enabled = false;
            if (uninstall) status.Set("Desinstalado.", Theme.Good);
            else if (warning != null) status.Set(warning, Theme.Warn);
            else status.Set("Instalado com sucesso.", Theme.Good);
            action.Text = uninstall ? "Fechar" : "Abrir o app";
            cancel.Text = "Fechar";
            cancel.Visible = !uninstall;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy) e.Cancel = true;   // não interrompe a instalação do driver pela metade
            base.OnFormClosing(e);
        }

        // Abre pelo Explorer para o app não herdar os privilégios de administrador do instalador.
        private static void OpenApp()
        {
            Process.Start("explorer.exe", "\"" + Path.Combine(Install.Folder, "JumpITUSB.exe") + "\"");
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (uninstall && done) Install.RemoveSelfLater();
        }
    }

    internal static class SetupProgram
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(Array.IndexOf(args, "/uninstall") >= 0));
        }
    }
}
