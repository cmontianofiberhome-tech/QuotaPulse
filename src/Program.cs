using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows.Forms;

namespace QuotaPulse
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string executable = null;
            if (args.Length == 2 && args[0] == "--codex" && Path.IsPathRooted(args[1]) && File.Exists(args[1])) executable = args[1];
            QuotaDiagnostics.Initialize();
            bool createdNew;
            try
            {
                using (var mutex = new Mutex(true, "Local\\QuotaPulse.Standalone", out createdNew))
                {
                    if (!createdNew)
                    {
                        if (Array.IndexOf(args, "--refresh") >= 0)
                        {
                            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\QuotaPulse.RefreshNow")) signal.Set();
                        }
                        else
                        {
                            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\QuotaPulse.Open")) signal.Set();
                        }
                        return;
                    }

                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var context = new QuotaApplicationContext(executable))
                    {
                        Application.Run(context);
                    }
                }
            }
            catch (Exception ex)
            {
                QuotaDiagnostics.Log("fatal", ex);
                throw;
            }
        }
    }

    internal static class QuotaDiagnostics
    {
        private static readonly object Sync = new object();
        private static readonly string LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QuotaPulse");
        private static readonly string LogPath = Path.Combine(LogDirectory, "runtime.log");
        private static bool initialized;

        public static void Initialize()
        {
            if (initialized)
            {
                return;
            }
            initialized = true;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Log("ui-thread", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Log("app-domain", e.ExceptionObject as Exception ?? new Exception(Convert.ToString(e.ExceptionObject)));
            };
            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
            {
                Log("unobserved-task", e.Exception);
                e.SetObserved();
            };
            LogMessage("startup", "QuotaPulse host started.");
        }

        public static void Log(string area, Exception exception)
        {
            if (exception == null)
            {
                return;
            }
            LogMessage(area, exception.GetType().FullName + ": " + exception.Message + Environment.NewLine + exception.StackTrace);
        }

        public static void LogMessage(string area, string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(LogDirectory);
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1024 * 1024)
                    {
                        File.Copy(LogPath, LogPath + ".1", true);
                        File.Delete(LogPath);
                    }
                    File.AppendAllText(
                        LogPath,
                        DateTimeOffset.Now.ToString("o") + " | " + area + " | " + message + Environment.NewLine,
                        new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }
    }

    internal sealed class QuotaApplicationContext : ApplicationContext, IDisposable
    {
        private readonly string stateDirectory;
        private Icon trayImage;
        private string trayKey;
        private readonly ToolStripMenuItem signInItem;
        private readonly string statusPath;
        private readonly string appearancePath;
        private readonly System.Windows.Forms.Timer maintenanceTimer;
        private readonly ContextMenuStrip menu;
        private readonly QuotaTrayIcon notifyIcon;
        private readonly ToolStripMenuItem valueItem;
        private readonly ToolStripMenuItem resetItem;
        private readonly ToolStripMenuItem statusItem;
        private readonly TaskbarHost taskbarHost;
        private readonly QuotaFlyout flyout;
        private readonly AppServerProvider provider;
        private QuotaAppearanceSettings appearance;
        private QuotaReading reading;
        private string providerStatus;
        private int maintenanceTickCount;
        private bool providerStarted;
        private bool disposed;

        private QuotaPreferences preferences;
        private QuotaRefreshSchedule schedule;
        private QuotaNotificationState notifications;
        private string preferencesPath, schedulePath, notificationsPath;
        private string usageHistoryPath;
        private QuotaUsageHistory usageHistory;
        private volatile bool resumed;
        private readonly EventWaitHandle refreshSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\QuotaPulse.RefreshNow");
        private readonly EventWaitHandle openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\QuotaPulse.Open");

        public QuotaApplicationContext(string executable)
        {
            stateDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuotaPulse");
            statusPath = Path.Combine(stateDirectory, "provider-status.txt");
            appearancePath = Path.Combine(stateDirectory, "appearance.json");
            Directory.CreateDirectory(stateDirectory);
            appearance = QuotaAppearanceSettings.Load(appearancePath);
            preferencesPath = Path.Combine(stateDirectory, "preferences.json");
            schedulePath = Path.Combine(stateDirectory, "refresh-schedule.json");
            notificationsPath = Path.Combine(stateDirectory, "notifications.json");
            preferences = QuotaPreferences.Load(preferencesPath);
            schedule = QuotaRefreshSchedule.Load(schedulePath);
            notifications = QuotaNotificationState.Load(notificationsPath);
            usageHistoryPath = Path.Combine(stateDirectory, "usage-history.json");
            usageHistory = QuotaUsageHistory.Load(usageHistoryPath);
            QuotaReading.RefreshIntervalMinutes = preferences.RefreshMinutes;

            menu = new ContextMenuStrip();
            menu.Renderer = new QuotaMenuRenderer();
            menu.Font = new Font("Segoe UI Variable Text", 9f, FontStyle.Regular);

            notifyIcon = new QuotaTrayIcon();
            notifyIcon.Icon = SystemIcons.Information;
            notifyIcon.Text = "QuotaPulse usage";
            notifyIcon.Visible = true;
            var titleItem = new ToolStripMenuItem("QuotaPulse");
            titleItem.Enabled = false;
            menu.Items.Add(titleItem);
            menu.Items.Add(new ToolStripSeparator());

            valueItem = new ToolStripMenuItem("Weekly: waiting...");
            valueItem.Enabled = false;
            menu.Items.Add(valueItem);

            resetItem = new ToolStripMenuItem("Resets: waiting...");
            resetItem.Enabled = false;
            menu.Items.Add(resetItem);

            statusItem = new ToolStripMenuItem("Status: starting");
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());

            var refreshItem = new ToolStripMenuItem("Refresh live usage now");
            refreshItem.Click += delegate { provider.RefreshNow(true); };
            menu.Items.Add(refreshItem);

            signInItem = new ToolStripMenuItem("Sign in with ChatGPT");
            signInItem.Click += delegate { provider.ToggleLogin(); };
            var accountItem = new ToolStripMenuItem("Open analytics");
            accountItem.Click += delegate { provider.ShowAccountWindow(); };
            menu.Items.Add(accountItem);
            menu.Items.Add(signInItem);

            var settingsItem = new ToolStripMenuItem("Appearance settings");
            settingsItem.Click += delegate { ShowAppearanceFlyout(); };
            menu.Items.Add(settingsItem);
            var preferencesItem = new ToolStripMenuItem("Refresh and notifications");
            preferencesItem.Click += delegate { flyout.ShowPreferences(taskbarHost.GetIndicatorScreenBounds()); };
            menu.Items.Add(preferencesItem);
            var historyItem = new ToolStripMenuItem("Reset history");
            historyItem.Click += delegate { flyout.ShowHistory(taskbarHost.GetIndicatorScreenBounds()); };
            menu.Items.Add(historyItem);

            var quitItem = new ToolStripMenuItem("Quit");
            quitItem.Click += delegate { ExitThread(); };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(quitItem);
            notifyIcon.ContextMenuStrip = menu;
            notifyIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleFlyout();
            };

            providerStatus = "connecting to Codex";
            reading = QuotaReading.CreateWaiting();
            taskbarHost = new TaskbarHost(menu, ToggleFlyout);
            taskbarHost.ApplySettings(appearance);
            taskbarHost.SetReading(reading);
            taskbarHost.Attach();

            flyout = new QuotaFlyout(
                delegate { provider.RefreshNow(true); },
                delegate { provider.AccountAction(); },
                delegate { ExitThread(); },
                ChangeWidgetStyle,
                ChangeColorMode);
            flyout.PanelTransparencyChanged = ChangePanelTransparency;
            flyout.ApplySettings(appearance);
            flyout.SetReading(reading);
            flyout.SetStatus(providerStatus);
            flyout.ConfigurePreferences(preferences, ChangePreferences, notifications);
            flyout.SetUsageHistory(usageHistory);
            provider = new AppServerProvider(stateDirectory, executable, OnLiveReading, OnProviderStatus);
            var cached = provider.CachedReading();
            if (cached != null) { reading = cached; reading.MarkUnavailable(); taskbarHost.SetReading(reading); flyout.SetReading(reading); }
            UpdateMenu();


            maintenanceTimer = new System.Windows.Forms.Timer();
            maintenanceTimer.Interval = 3000;
            maintenanceTimer.Tick += OnMaintenanceTick;
            maintenanceTimer.Start();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) resumed = true;
        }

        private void SaveSchedule()
        {
            try { schedule.Save(schedulePath); }
            catch (Exception ex) { QuotaDiagnostics.Log("refresh-schedule", ex); }
        }

        private void ChangePreferences(QuotaPreferences value)
        {
            value.Save(preferencesPath);
            bool intervalChanged = value.RefreshMinutes != preferences.RefreshMinutes;
            preferences = value;
            QuotaReading.RefreshIntervalMinutes = value.RefreshMinutes;
            if (intervalChanged) schedule.Reconfigure(value.RefreshMinutes, DateTimeOffset.UtcNow);
            SaveSchedule();
            flyout.ConfigurePreferences(preferences, ChangePreferences, notifications);
            reading.RefreshFreshness();
            taskbarHost.SetReading(reading);
            flyout.SetReading(reading);
            UpdateMenu();
            if (intervalChanged && schedule.IsDue(DateTimeOffset.UtcNow)) provider.RefreshNow(false);
        }

        private void OnMaintenanceTick(object sender, EventArgs e)
        {
            try
            {
                if (!providerStarted)
                {
                    providerStarted = true;
                    provider.Start();
                }

                if (resumed)
                {
                    resumed = false;
                    if (schedule.IsDue(DateTimeOffset.UtcNow))
                    {
                        reading.MarkUnavailable();
                        taskbarHost.SetReading(reading);
                        flyout.SetReading(reading);
                        UpdateMenu();
                    }
                }
                if (schedule.IsDue(DateTimeOffset.UtcNow) && !provider.IsBusy && !provider.AccountFlowProtected)
                    provider.RefreshNow(false);
                provider.CheckLoginTimeout();
                if (refreshSignal.WaitOne(0)) provider.RefreshNow(true);
                if (openSignal.WaitOne(0))
                    flyout.ShowUsage(taskbarHost.GetIndicatorScreenBounds());
                flyout.SetNextRefresh(schedule.NextRefresh);

                taskbarHost.EnsureAttached();
                notifyIcon.EnsureVisible();
                maintenanceTickCount++;
                if (maintenanceTickCount >= 10)
                {
                    maintenanceTickCount = 0;
                    QuotaTheme.InvalidateCache();
                    taskbarHost.RefreshTheme();
                    flyout.RefreshTheme();
                }

                bool wasStale = reading.IsStale;
                reading.RefreshFreshness();
                if (wasStale != reading.IsStale)
                {
                    taskbarHost.SetReading(reading);
                    flyout.SetReading(reading);
                    UpdateMenu();
                }
                if (flyout.Visible) flyout.SetReading(reading);
            }
            catch (Exception ex)
            {
                QuotaDiagnostics.Log("maintenance", ex);
            }
        }

        private void RecordUsage(QuotaReading value)
        {
            try { if (usageHistory.Record(value)) usageHistory.Save(usageHistoryPath); }
            catch (Exception ex) { QuotaDiagnostics.Log("usage-history", ex); }
            flyout.SetUsageHistory(usageHistory);
        }

        private void OnLiveReading(QuotaReading value)
        {
            if (disposed || (!QuotaProviderPolicy.CanReplaceReading(reading, value, DateTimeOffset.UtcNow) && value.ObservedAt != reading.ObservedAt)) return;
            bool weeklyLimitReset = false;
            try { weeklyLimitReset = notifications.Observe(notificationsPath, value, reading, preferences.ResetNotifications); }
            catch (Exception ex) { QuotaDiagnostics.Log("notification-state", ex); }
            RecordUsage(value);
            schedule.Succeed(value.ObservedAt, preferences.RefreshMinutes);
            SaveSchedule();

            reading = value;
            taskbarHost.SetReading(reading);
            flyout.SetReading(reading);
            UpdateMenu();

            if (weeklyLimitReset)
            {
                try
                {
                    notifyIcon.ShowBalloonTip(
                        8000,
                        "Codex weekly limit reset",
                        value.RemainingPercent == 100
                            ? "Your weekly usage is back to 100%. Resets " + value.ResetDisplay + "."
                            : "Your weekly limit reset and usage is now " + value.DisplayText + ". Resets " + value.ResetDisplay + ".",
                        ToolTipIcon.Info,
                        preferences.NotificationSound);
                }
                catch (Exception ex)
                {
                    QuotaDiagnostics.Log("reset-notification", ex);
                }
            }
        }

        private void OnProviderStatus(string value, bool showResult)
        {
            if (disposed) return;
            providerStatus = value;
            if (value.StartsWith("refreshing", StringComparison.OrdinalIgnoreCase))
            {
                schedule.NextRefresh = DateTimeOffset.UtcNow.AddMinutes(2);
                SaveSchedule();
            }
            if (value.StartsWith("refresh failed", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("sign-in required", StringComparison.OrdinalIgnoreCase))
            {
                schedule.Fail(preferences.RefreshMinutes, DateTimeOffset.UtcNow,
                    value.StartsWith("sign-in required", StringComparison.OrdinalIgnoreCase));
                SaveSchedule();
                reading.MarkUnavailable();
                taskbarHost.SetReading(reading);
                flyout.SetReading(reading);
            }
            flyout.SetStatus(value);
            flyout.SetNextRefresh(schedule.NextRefresh);
            try
            {
                File.WriteAllText(
                    statusPath,
                    DateTimeOffset.Now.ToString("o") + " | " + value,
                    new UTF8Encoding(false));
            }
            catch
            {
            }
            UpdateMenu();
            if (showResult)
            {
                taskbarHost.ShowBalloonText(value);
            }
        }

        private void ToggleFlyout()
        {
            if (flyout.Visible)
            {
                flyout.Hide();
                return;
            }
            flyout.ShowUsage(taskbarHost.GetIndicatorScreenBounds());
        }

        private void ShowAppearanceFlyout()
        {
            flyout.ShowAppearance(taskbarHost.GetIndicatorScreenBounds());
        }

        private void ChangeWidgetStyle(QuotaWidgetStyle value)
        {
            ApplyAppearance(appearance.WithWidgetStyle(value));
        }

        private void ChangeColorMode(QuotaColorMode value)
        {
            ApplyAppearance(appearance.WithColorMode(value));
        }

        private void ChangePanelTransparency(int value)
        {
            ApplyAppearance(appearance.WithPanelTransparency(value));
        }

        private void ApplyAppearance(QuotaAppearanceSettings value)
        {
            try
            {
                value.Save(appearancePath);
                appearance = value;
                taskbarHost.ApplySettings(appearance);
                flyout.ApplySettings(appearance);
                taskbarHost.EnsureAttached();
            }
            catch (Exception ex)
            {
                taskbarHost.ShowBalloonText("Appearance was not saved: " + ex.Message);
            }
        }

        private void UpdateMenu()
        {
            signInItem.Text = provider != null && provider.AccountFlowProtected ? "Cancel sign-in" : "Sign in with ChatGPT";
            string key = reading.DisplayText + ":" + reading.IsStale;
            if (key != trayKey)
            {
                var previous = trayImage;
                notifyIcon.Icon = trayImage = CreateIcon(reading.IsWaiting ? (decimal?)null : reading.RemainingPercent, reading.IsStale);
                trayKey = key;
                if (previous != null) previous.Dispose();
            }
            string shortText = reading.FiveHourPercent.HasValue ? "5h " + reading.FiveHourPercent.Value + "% | " : "";
            string tooltip = shortText + "Weekly " + reading.DisplayText + " | Resets " + reading.ResetDisplay +
                " | " + (reading.IsWaiting ? "waiting" : reading.IsStale ? "stale" : "live");
            notifyIcon.Text = tooltip;
            valueItem.Text = shortText + "Weekly: " + reading.DisplayText + " remaining";
            resetItem.Text = "Resets: " + reading.ResetDisplay;

            if (reading.IsWaiting)
            {
                statusItem.Text = "Status: " + providerStatus;
            }
            else if (reading.IsStale)
            {
                statusItem.Text = "Status: stale - last update " + reading.UpdatedLabel;
            }
            else if (providerStatus.StartsWith("refresh failed", StringComparison.OrdinalIgnoreCase))
            {
                statusItem.Text = "Status: " + providerStatus;
            }
            else
            {
                statusItem.Text = "Status: live - updated " + reading.UpdatedLabel;
            }
        }

        private static Icon CreateIcon(decimal? remaining, bool stale)
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bitmap))
            using (var background = new SolidBrush(Color.FromArgb(21,31,29)))
            using (var accent = new SolidBrush(Color.FromArgb(137,235,182)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(background, 1, 1, 30, 30);
                if (remaining.HasValue)
                {
                    string text = decimal.Round(remaining.Value, 0, MidpointRounding.AwayFromZero).ToString("0");
                    using (var font = new Font("Segoe UI", text.Length == 3 ? 13 : 17, FontStyle.Bold, GraphicsUnit.Pixel))
                        TextRenderer.DrawText(g, text, font, new Rectangle(0, 0, 32, 32),
                            stale ? Color.Silver : remaining <= 20 ? Color.Orange : Color.FromArgb(137,235,182),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                else
                {
                    g.FillRectangle(accent, 8, 17, 4, 7);
                    g.FillRectangle(accent, 14, 13, 4, 11);
                    g.FillRectangle(accent, 20, 8, 4, 16);
                }
                IntPtr handle = bitmap.GetHicon();
                try { using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        protected override void ExitThreadCore()
        {
            Dispose();
            base.ExitThreadCore();
        }

        public new void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            refreshSignal.Dispose();
            openSignal.Dispose();
            if (maintenanceTimer != null)
            {
                maintenanceTimer.Stop();
                maintenanceTimer.Dispose();
            }
            if (taskbarHost != null)
            {
                taskbarHost.Dispose();
            }
            if (provider != null)
            {
                provider.Dispose();
            }
            if (flyout != null)
            {
                flyout.Dispose();
            }
            if (menu != null)
            {
                menu.Dispose();
            }
            if (notifyIcon != null)
            {
                notifyIcon.Visible = false;
                notifyIcon.Dispose();
                if (trayImage != null) trayImage.Dispose();
            }
        }
    }

}
