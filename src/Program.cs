using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("RouteQuiet")]
[assembly: AssemblyDescription("Playback-session control for Windows")]
[assembly: AssemblyProduct("RouteQuiet")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

namespace RouteQuiet
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool background = args.Any(argument =>
                StringComparer.OrdinalIgnoreCase.Equals(argument, "--tray"));
            bool firstInstance;
            using (var gate = new Mutex(true, @"Local\RouteQuiet.Dashboard.01", out firstInstance))
            {
                if (!firstInstance)
                {
                    if (!background)
                        MessageBox.Show("RouteQuiet is already running. Open it from the notification area.",
                            "RouteQuiet", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new TrayApplication(background))
                    Application.Run(app);
            }
        }
    }

    internal sealed class TrayApplication : ApplicationContext
    {
        private readonly MainWindow window;
        private readonly AudioPolicy policy;
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly System.Windows.Forms.Timer refreshTimer;
        private readonly SemaphoreSlim operation = new SemaphoreSlim(1, 1);
        private bool exiting;
        private bool disposed;
        private bool controlsBusy;
        private string status = "Looking for Windows playback devices...";
        private int managed;

        public TrayApplication(bool background)
        {
            var audio = new CoreAudio();
            var settings = new SettingsStore(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RouteQuiet", "settings.json"));
            policy = new AudioPolicy(settings, audio.Scan, audio.TrySetMute);

            icon = CreateTrayIcon();
            window = new MainWindow { Icon = icon };
            // Create the message target for the timer and async continuations without
            // showing the dashboard during a Windows sign-in launch.
            var handle = window.Handle;
            window.FormClosing += (sender, args) =>
            {
                if (!exiting && args.CloseReason == CloseReason.UserClosing)
                {
                    args.Cancel = true;
                    window.Hide();
                }
            };
            window.RefreshRequested += async () => await Refresh(false);
            window.RuleSelected += async session => await Refresh(false, () => policy.SelectRule(session));
            window.ClearRuleRequested += async () => await Refresh(false, () => policy.SelectRule(null));
            window.ProtectionToggleRequested += async () => await Refresh(false, policy.Toggle);
            window.StartupToggled += async enabled => await Refresh(false, () => LoginStartup.Set(enabled));

            var menu = new ContextMenuStrip();
            menu.Items.Add("Open RouteQuiet", null, (sender, args) => window.ShowForUser());
            menu.Items.Add("Refresh devices", null, async (sender, args) => await Refresh(false));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit and restore", null, async (sender, args) => await Quit());
            tray = new NotifyIcon { Icon = icon, Text = "RouteQuiet", Visible = true, ContextMenuStrip = menu };
            tray.MouseDoubleClick += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    window.ShowForUser();
            };

            RenderState();
            refreshTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            refreshTimer.Tick += async (sender, args) => await Refresh(true);
            refreshTimer.Start();
            if (!background)
                window.ShowForUser();
            window.BeginInvoke(new Action(async () => await Refresh(true)));
        }

        private async Task Refresh(bool automatic, Action change = null)
        {
            if (exiting || (automatic && operation.CurrentCount == 0))
                return;

            await operation.WaitAsync();
            try
            {
                if (exiting)
                    return;
                if (!automatic)
                {
                    controlsBusy = true;
                    RenderState();
                }
                PolicyResult result = await Task.Run(() =>
                {
                    if (change != null)
                        change();
                    return policy.Update(false);
                });
                managed = result.ManagedCount;
                status = result.Status;
                window.ApplySnapshot(result.Snapshot);
            }
            catch (Exception error)
            {
                status = "Update failed. " + error.Message;
            }
            finally
            {
                controlsBusy = false;
                operation.Release();
                if (!exiting)
                    RenderState();
            }
        }

        private void RenderState()
        {
            window.UpdateState(policy.Rule, policy.Enabled, managed, LoginStartup.IsEnabled(), status, controlsBusy);
            tray.Text = policy.Enabled ? "RouteQuiet - protection enabled" : "RouteQuiet - monitor only";
        }

        private async Task Quit()
        {
            if (exiting)
                return;
            exiting = true;
            refreshTimer.Stop();

            await operation.WaitAsync();
            try
            {
                PolicyResult result = await Task.Run(() => policy.Update(true));
                if (result.PendingRestores > 0)
                    WarnOnExit("Some sessions could not be restored. RouteQuiet will retry when it next starts.");
            }
            catch (Exception error)
            {
                WarnOnExit("Audio state could not be fully restored. " + error.Message);
            }
            finally
            {
                operation.Release();
                tray.Visible = false;
                window.Close();
                ExitThread();
            }
        }

        private static void WarnOnExit(string message)
        {
            MessageBox.Show(message, "RouteQuiet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                refreshTimer.Dispose();
                tray.Visible = false;
                var menu = tray.ContextMenuStrip;
                tray.Dispose();
                if (menu != null)
                    menu.Dispose();
                window.Dispose();
                icon.Dispose();
                operation.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Icon CreateTrayIcon()
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var drawing = Graphics.FromImage(bitmap))
            using (var fill = new SolidBrush(Color.FromArgb(22, 55, 61)))
            using (var wave = new Pen(Color.FromArgb(123, 232, 204), 2.5f))
            {
                drawing.SmoothingMode = SmoothingMode.AntiAlias;
                drawing.FillEllipse(fill, 0, 0, 31, 31);
                wave.StartCap = LineCap.Round;
                wave.EndCap = LineCap.Round;
                drawing.DrawLines(wave, new[] {
                    new Point(5, 16), new Point(10, 16), new Point(13, 10),
                    new Point(18, 22), new Point(21, 16), new Point(26, 16)
                });
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (var native = Icon.FromHandle(handle))
                        return (Icon)native.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }

    internal static class LoginStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string EntryName = "RouteQuiet";

        private static string Command
        {
            get { return "\"" + Application.ExecutablePath + "\" --tray"; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && StringComparer.OrdinalIgnoreCase.Equals(
                        key.GetValue(EntryName) as string, Command);
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        public static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null)
                    throw new InvalidOperationException("Windows sign-in settings are not accessible.");
                if (enabled)
                    key.SetValue(EntryName, Command, RegistryValueKind.String);
                else
                    key.DeleteValue(EntryName, false);
            }
        }
    }
}
