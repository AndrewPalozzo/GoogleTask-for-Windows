using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GoogleTasksApplet
{
    internal static class Program
    {
        private const string MutexName = "Local\\GoogleTasksApplet_SingleInstance_v1";
        private const string ActivateEventName = "Local\\GoogleTasksApplet_Activate_v1";

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(ActivateEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch
                    {
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName))
                {
                    var form = new TasksForm(activateEvent);
                    Application.Run(form);
                }
            }
        }
    }

    internal sealed class AppSettings
    {
        public int X = -1;
        public int Y = -1;
        public int Width = 360;
        public int Height = 760;
        public bool HasSavedBounds = false;
        public bool TopMost = false;
        public bool CloseToTray = false;

        private static string SettingsDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GoogleTasksApplet");
            }
        }

        private static string SettingsPath
        {
            get { return Path.Combine(SettingsDir, "settings.ini"); }
        }

        public static string UserDataFolder
        {
            get { return Path.Combine(SettingsDir, "WebView2"); }
        }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath))
                {
                    return s;
                }

                string[] lines = File.ReadAllLines(SettingsPath);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int intVal;
                    bool boolVal;
                    if (key == "X" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out intVal))
                    {
                        s.X = intVal;
                        s.HasSavedBounds = true;
                    }
                    else if (key == "Y" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out intVal))
                    {
                        s.Y = intVal;
                    }
                    else if (key == "Width" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out intVal))
                    {
                        s.Width = Math.Max(280, intVal);
                    }
                    else if (key == "Height" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out intVal))
                    {
                        s.Height = Math.Max(400, intVal);
                    }
                    else if (key == "TopMost" && bool.TryParse(val, out boolVal))
                    {
                        s.TopMost = boolVal;
                    }
                    else if (key == "CloseToTray" && bool.TryParse(val, out boolVal))
                    {
                        s.CloseToTray = boolVal;
                    }
                }
            }
            catch
            {
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                var lines = new List<string>();
                lines.Add("X=" + X.ToString(CultureInfo.InvariantCulture));
                lines.Add("Y=" + Y.ToString(CultureInfo.InvariantCulture));
                lines.Add("Width=" + Width.ToString(CultureInfo.InvariantCulture));
                lines.Add("Height=" + Height.ToString(CultureInfo.InvariantCulture));
                lines.Add("TopMost=" + TopMost.ToString());
                lines.Add("CloseToTray=" + CloseToTray.ToString());
                File.WriteAllLines(SettingsPath, lines.ToArray());
            }
            catch
            {
            }
        }
    }

    internal sealed class TasksForm : Form
    {
        private const string TasksUrl = "https://tasks.google.com/embed/?origin=https://calendar.google.com&fullWidth=1";

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly AppSettings _settings;
        private readonly EventWaitHandle _activateEvent;
        private readonly WebView2 _webView;
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _alwaysOnTopItem;
        private readonly ToolStripMenuItem _closeToTrayItem;
        private readonly Label _statusLabel;

        private bool _forceExit = false;
        private bool _isLoaded = false;
        private volatile bool _disposing = false;

        public TasksForm(EventWaitHandle activateEvent)
        {
            _activateEvent = activateEvent;
            _settings = AppSettings.Load();

            Text = "Tasks";
            BackColor = Color.FromArgb(32, 33, 36);
            MinimumSize = new Size(280, 420);
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            TopMost = _settings.TopMost;

            try
            {
                Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null)
                {
                    Icon = appIcon;
                }
            }
            catch
            {
            }

            ApplyInitialBounds();

            _statusLabel = new Label();
            _statusLabel.Text = "Loading Google Tasks...";
            _statusLabel.ForeColor = Color.FromArgb(200, 200, 204);
            _statusLabel.BackColor = Color.FromArgb(32, 33, 36);
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            _statusLabel.Font = new Font("Segoe UI", 9.5f);

            _webView = new WebView2();
            _webView.Dock = DockStyle.Fill;
            _webView.DefaultBackgroundColor = Color.White;
            _webView.Visible = false;
            _webView.KeyDown += WebView_KeyDown;

            Controls.Add(_webView);
            Controls.Add(_statusLabel);

            var trayMenu = new ContextMenuStrip();
            var showItem = new ToolStripMenuItem("Show Tasks");
            showItem.Font = new Font(showItem.Font, FontStyle.Bold);
            showItem.Click += delegate { RestoreAndFocus(); };

            _alwaysOnTopItem = new ToolStripMenuItem("Always on Top");
            _alwaysOnTopItem.CheckOnClick = true;
            _alwaysOnTopItem.Checked = _settings.TopMost;
            _alwaysOnTopItem.Click += delegate
            {
                TopMost = _alwaysOnTopItem.Checked;
                _settings.TopMost = TopMost;
                _settings.Save();
            };

            _closeToTrayItem = new ToolStripMenuItem("Minimize to Tray on Close");
            _closeToTrayItem.CheckOnClick = true;
            _closeToTrayItem.Checked = _settings.CloseToTray;
            _closeToTrayItem.Click += delegate
            {
                _settings.CloseToTray = _closeToTrayItem.Checked;
                _settings.Save();
            };

            var dockRightItem = new ToolStripMenuItem("Dock to Right Edge");
            dockRightItem.Click += delegate { DockToEdge(true); };

            var dockLeftItem = new ToolStripMenuItem("Dock to Left Edge");
            dockLeftItem.Click += delegate { DockToEdge(false); };

            var reloadItem = new ToolStripMenuItem("Reload (F5)");
            reloadItem.Click += delegate { ReloadTasks(); };

            var clearSessionItem = new ToolStripMenuItem("Sign Out / Reset Session...");
            clearSessionItem.Click += delegate { ResetSession(); };

            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate
            {
                _forceExit = true;
                Close();
            };

            trayMenu.Items.Add(showItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(_alwaysOnTopItem);
            trayMenu.Items.Add(_closeToTrayItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(dockRightItem);
            trayMenu.Items.Add(dockLeftItem);
            trayMenu.Items.Add(reloadItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(clearSessionItem);
            trayMenu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Text = "Google Tasks";
            _trayIcon.Icon = Icon ?? SystemIcons.Application;
            _trayIcon.ContextMenuStrip = trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (Visible && WindowState != FormWindowState.Minimized && ContainsFocus)
                    {
                        Hide();
                    }
                    else
                    {
                        RestoreAndFocus();
                    }
                }
            };

            StartActivateListener();

            Load += TasksForm_Load;
            Move += TasksForm_BoundsChanged;
            Resize += TasksForm_BoundsChanged;
            FormClosing += TasksForm_FormClosing;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                int useDark = 1;
                if (DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
                }

                // Match #202124 (BGR: 0x00242120) on Windows 11
                int captionBgr = 0x00242120;
                DwmSetWindowAttribute(Handle, DWMWA_CAPTION_COLOR, ref captionBgr, sizeof(int));

                int textBgr = 0x00FFFFFF;
                DwmSetWindowAttribute(Handle, DWMWA_TEXT_COLOR, ref textBgr, sizeof(int));
            }
            catch
            {
            }
        }

        private void ApplyInitialBounds()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (_settings.HasSavedBounds)
            {
                int w = Math.Min(_settings.Width, wa.Width);
                int h = Math.Min(_settings.Height, wa.Height);
                Rectangle candidate = new Rectangle(_settings.X, _settings.Y, w, h);

                bool visibleOnAnyScreen = false;
                foreach (Screen scr in Screen.AllScreens)
                {
                    if (scr.WorkingArea.IntersectsWith(candidate))
                    {
                        visibleOnAnyScreen = true;
                        break;
                    }
                }

                if (visibleOnAnyScreen)
                {
                    Bounds = candidate;
                    return;
                }
            }

            // Default: narrow right-side panel matching screenshot (~1:2.1 ratio)
            float scale = 1.0f;
            using (Graphics g = CreateGraphics())
            {
                scale = g.DpiX / 96.0f;
            }
            int defW = (int)Math.Round(360 * scale);
            int defH = Math.Min((int)Math.Round(760 * scale), wa.Height - (int)Math.Round(32 * scale));
            defW = Math.Min(defW, wa.Width - 32);

            int x = wa.Right - defW - (int)Math.Round(12 * scale);
            int y = wa.Top + (int)Math.Round(16 * scale);
            Bounds = new Rectangle(x, y, defW, defH);
        }

        private void DockToEdge(bool rightSide)
        {
            Screen scr = Screen.FromControl(this);
            Rectangle wa = scr.WorkingArea;
            WindowState = FormWindowState.Normal;
            int w = Width;
            int h = Math.Min(Math.Max(Height, wa.Height - 24), wa.Height);
            int x = rightSide ? (wa.Right - w) : wa.Left;
            int y = wa.Top + (wa.Height - h) / 2;
            Bounds = new Rectangle(x, y, w, h);
            RestoreAndFocus();
            SaveBounds();
        }

        private void StartActivateListener()
        {
            var t = new Thread(delegate()
            {
                while (!_disposing)
                {
                    try
                    {
                        if (_activateEvent.WaitOne(500))
                        {
                            if (_disposing) break;
                            BeginInvoke(new Action(RestoreAndFocus));
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RestoreAndFocus()
        {
            if (!Visible)
            {
                Show();
            }
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Activate();
            BringToFront();
            if (_webView != null && _webView.Visible)
            {
                _webView.Focus();
            }
        }

        private async void TasksForm_Load(object sender, EventArgs e)
        {
            await InitializeWebViewAsync();
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                Directory.CreateDirectory(AppSettings.UserDataFolder);
                var env = await CoreWebView2Environment.CreateAsync(null, AppSettings.UserDataFolder);
                await _webView.EnsureCoreWebView2Async(env);

                CoreWebView2 core = _webView.CoreWebView2;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.IsBuiltInErrorPageEnabled = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsZoomControlEnabled = true;

                core.NewWindowRequested += Core_NewWindowRequested;
                core.NavigationStarting += Core_NavigationStarting;
                core.NavigationCompleted += Core_NavigationCompleted;

                _webView.Source = new Uri(TasksUrl);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = "Failed to initialize WebView2:\n" + ex.Message;
            }
        }

        private static bool IsInAppHost(Uri uri)
        {
            if (uri == null) return false;
            if (uri.Scheme == "about" || uri.Scheme == "data" || uri.Scheme == "blob") return true;
            if (uri.Scheme != "https" && uri.Scheme != "http") return false;

            string host = uri.Host.ToLowerInvariant();
            if (host == "tasks.google.com") return true;
            if (host == "accounts.google.com") return true;
            if (host == "accounts.youtube.com") return true;
            if (host == "myaccount.google.com") return true;
            if (host == "gds.google.com") return true;
            if (host == "consent.google.com") return true;
            if (host == "ogs.google.com") return true;
            if (host == "policies.google.com") return true;
            return false;
        }

        private static void OpenExternal(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void Core_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            Uri uri;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out uri))
            {
                e.Handled = true;
                if (IsInAppHost(uri))
                {
                    _webView.CoreWebView2.Navigate(e.Uri);
                }
                else
                {
                    OpenExternal(e.Uri);
                }
            }
        }

        private void Core_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Uri uri;
            if (e.IsUserInitiated && Uri.TryCreate(e.Uri, UriKind.Absolute, out uri))
            {
                if (!IsInAppHost(uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
                {
                    e.Cancel = true;
                    OpenExternal(e.Uri);
                }
            }
        }

        private void Core_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!_isLoaded)
            {
                _isLoaded = true;
                _webView.Visible = true;
                _statusLabel.Visible = false;
            }
        }

        private void ReloadTasks()
        {
            if (_webView != null && _webView.CoreWebView2 != null)
            {
                _webView.CoreWebView2.Navigate(TasksUrl);
            }
        }

        private void WebView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5 || (e.Control && e.KeyCode == Keys.R))
            {
                e.Handled = true;
                ReloadTasks();
            }
            else if (e.Control && e.Shift && e.KeyCode == Keys.T)
            {
                e.Handled = true;
                TopMost = !TopMost;
                _alwaysOnTopItem.Checked = TopMost;
                _settings.TopMost = TopMost;
                _settings.Save();
            }
        }

        private void ResetSession()
        {
            DialogResult res = MessageBox.Show(
                this,
                "Clear saved Google sign-in data for this applet and restart?",
                "Reset Google Tasks Session",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res != DialogResult.Yes) return;

            try
            {
                string udf = AppSettings.UserDataFolder;
                _forceExit = true;
                _trayIcon.Visible = false;
                _webView.Dispose();

                // Schedule cleanup after exit and relaunch
                string cmdArgs = string.Format(
                    "/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"{0}\" & start \"\" \"{1}\"",
                    udf,
                    Application.ExecutablePath);
                Process.Start(new ProcessStartInfo("cmd.exe", cmdArgs)
                {
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    UseShellExecute = false
                });
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not reset session: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void TasksForm_BoundsChanged(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Normal && Visible)
            {
                SaveBounds();
            }
        }

        private void SaveBounds()
        {
            _settings.X = Location.X;
            _settings.Y = Location.Y;
            _settings.Width = Size.Width;
            _settings.Height = Size.Height;
            _settings.HasSavedBounds = true;
            _settings.Save();
        }

        private void TasksForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_forceExit && e.CloseReason == CloseReason.UserClosing && _settings.CloseToTray)
            {
                e.Cancel = true;
                SaveBounds();
                Hide();
                return;
            }

            _disposing = true;
            if (WindowState == FormWindowState.Normal)
            {
                SaveBounds();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }
    }
}
