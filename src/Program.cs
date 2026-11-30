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

[assembly: AssemblyTitle(RouteQuiet.Program.DisplayName)]
[assembly: AssemblyDescription("Sonar and Discord screen-share echo fix for Windows")]
[assembly: AssemblyProduct(RouteQuiet.Program.DisplayName)]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.1")]
[assembly: AssemblyInformationalVersion("0.2.0-preview.2")]

namespace RouteQuiet
{
    internal static class Program
    {
        internal const string DisplayName = "Screen Share Echo Fix";

        [STAThread]
        private static void Main(string[] args)
        {
            bool legacyTray = args.Any(argument =>
                StringComparer.OrdinalIgnoreCase.Equals(argument, "--tray"));
            bool launchAtSignIn = legacyTray || args.Any(argument =>
                StringComparer.OrdinalIgnoreCase.Equals(argument, LoginStartup.Argument));
            bool firstInstance;
            using (var gate = new Mutex(true, @"Local\RouteQuiet.Dashboard.01", out firstInstance))
            {
                if (!firstInstance)
                {
                    if (!launchAtSignIn)
                        MessageBox.Show(DisplayName + " is already running. Open it from the notification area.",
                            DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Keep prior mute receipts available after upgrading from RouteQuiet.
                var settings = new SettingsStore(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RouteQuiet", "settings.json"));
                using (var app = new TrayApplication(legacyTray, settings))
                    Application.Run(app);
            }
        }
    }

    internal sealed class TrayApplication : ApplicationContext
    {
        private readonly MainWindow window;
        private readonly SettingsStore settings;
        private readonly bool legacyTray;
        private readonly SonarEchoFix fix;
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly System.Windows.Forms.Timer refreshTimer;
        private readonly SemaphoreSlim operation = new SemaphoreSlim(1, 1);
        private bool exiting;
        private bool disposed;
        private bool controlsBusy;
        private string status;
        private int managed;

        public TrayApplication(bool legacyTray, SettingsStore settings)
        {
            this.settings = settings;
            this.legacyTray = legacyTray;
            var audio = new CoreAudio();
            fix = new SonarEchoFix(settings, audio.Scan, audio.TrySetMute);
            status = settings.LoadError ?? (fix.AutoFixEnabled
                ? "Checking the Sonar playback path..."
                : SonarEchoFix.ReadyMessage);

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
            window.AutoFixChanged += async enabled => await Refresh(false, () => fix.SetAutoFix(enabled));
            window.StartupChanged += async enabled => await Refresh(false, () => LoginStartup.Set(enabled));
            window.StartInTrayChanged += async enabled => await Refresh(false, () => settings.SetStartInTray(enabled));

            var menu = new ContextMenuStrip();
            menu.Items.Add("Open " + Program.DisplayName, null, (sender, args) => window.ShowForUser());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit and restore", null, async (sender, args) => await Quit());
            tray = new NotifyIcon { Icon = icon, Text = Program.DisplayName, Visible = true, ContextMenuStrip = menu };
            tray.MouseDoubleClick += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    window.ShowForUser();
            };

            RenderState();
            refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            refreshTimer.Tick += async (sender, args) => await Refresh(true);
            if (!StartsInTray)
                window.ShowForUser();
            window.BeginInvoke(new Action(async () => await Refresh(true)));
        }

        private bool StartsInTray
        {
            get { return settings.State.StartInTray ?? legacyTray; }
        }

        private async Task Refresh(bool automatic, Action change = null)
        {
            if (exiting || (automatic && (operation.CurrentCount == 0 || !fix.NeedsPolling)))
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
                    return fix.Update(false);
                });
                managed = result.ManagedCount;
                status = result.Status;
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
                {
                    RenderState();
                    refreshTimer.Enabled = fix.NeedsPolling;
                }
            }
        }

        private void RenderState()
        {
            window.UpdateState(fix.AutoFixEnabled, LoginStartup.IsEnabled(),
                StartsInTray, controlsBusy, managed, status);
            tray.Text = Program.DisplayName + (fix.AutoFixEnabled ? " - automatic fix on" : " - idle");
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
                PolicyResult result = await Task.Run(() => fix.Update(true));
                if (result.PendingRestores > 0)
                    WarnOnExit("Some sessions could not be restored. The app will retry when you next open it.");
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
            MessageBox.Show(message, Program.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        internal const string Argument = "--startup";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Reuse the existing startup slot so opting in replaces the previous executable.
        private const string EntryName = "RouteQuiet";

        private static string QuotedExecutable
        {
            get { return "\"" + Application.ExecutablePath + "\""; }
        }

        private static string Command
        {
            get { return QuotedExecutable + " " + Argument; }
        }

        private static bool MatchesCurrentExecutable(string command)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(command, Command)
                || StringComparer.OrdinalIgnoreCase.Equals(command, QuotedExecutable + " --tray");
        }

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && MatchesCurrentExecutable(key.GetValue(EntryName) as string);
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
                else if (MatchesCurrentExecutable(key.GetValue(EntryName) as string))
                    key.DeleteValue(EntryName, false);
            }
        }
    }
}
