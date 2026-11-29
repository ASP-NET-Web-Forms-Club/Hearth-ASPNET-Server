using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using HearthPortableWebServer.Manager.Models;
using HearthPortableWebServer.Manager.Services;

namespace HearthPortableWebServer.Manager.UI
{
    public partial class MainForm : Form
    {
        private ManagerConfig _config;
        private SiteEntry _selectedSite;
        private bool _isClosingExplicit;
        private System.Windows.Forms.Timer _windowSaveTimer;
        private bool _isLoaded;
        private bool _serviceConnected;
        private Dictionary<int, ManagerIpc.SiteStatusDto> _serviceStatuses;

        public MainForm()
        {
            InitializeComponent();

            Icon appIcon = LoadAppIcon();
            if (appIcon != null)
            {
                this.Icon = appIcon;
                if (this.trayIcon != null)
                {
                    this.trayIcon.Icon = appIcon;
                }
            }

            // "About" button, right-aligned on the toolbar.
            ToolStripButton btnAbout = new ToolStripButton("ⓘ About");
            btnAbout.Name = "btnAbout";
            btnAbout.Alignment = ToolStripItemAlignment.Right;
            btnAbout.Click += (s, e) =>
            {
                using (AboutForm about = new AboutForm(this.Icon))
                {
                    about.ShowDialog(this);
                }
            };
            this.toolStrip.Items.Add(btnAbout);

            _windowSaveTimer = new System.Windows.Forms.Timer();
            _windowSaveTimer.Interval = 3000;
            _windowSaveTimer.Tick += WindowSaveTimer_Tick;

            LoadWindowLayout();
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            LoadWindowLayout();

            _config = ManagerConfig.Load();
            // Query the Windows Service first if it is running for this folder.
            PollServiceStatus();
            // Clean up processes left over from sites that were deleted or re-configured.
            if (_serviceConnected)
            {
                ManagerIpcClient.TryStopOrphans();
            }
            else
            {
                ProcessSupervisor.StopOrphans(_config.Sites);
                // Standalone mode first launch: if no sites are running yet, clear stale manual_stopped.txt
                // and auto-start any sites configured with AutoStart = true.
                bool anyAlreadyRunning = false;
                foreach (SiteEntry s in _config.Sites)
                {
                    if (ProcessSupervisor.IsRunning(s.Port))
                    {
                        anyAlreadyRunning = true;
                        break;
                    }
                }
                if (!anyAlreadyRunning)
                {
                    ManagerConfig.ClearManualStops();
                    foreach (SiteEntry s in _config.Sites)
                    {
                        if (s.AutoStart)
                        {
                            string startErr;
                            ProcessSupervisor.StartSite(s, true, out startErr);
                        }
                    }
                }
            }
            PopulateSiteList();

            if (lvSites.Items.Count > 0)
            {
                lvSites.Items[0].Selected = true;
            }
            else
            {
                UpdateDetailsPanel(null);
            }

            statusTimer.Start();
            RefreshAllStatus();

            _isLoaded = true;
        }

        private void PopulateSiteList()
        {
            lvSites.BeginUpdate();
            lvSites.Items.Clear();

            foreach (SiteEntry site in _config.Sites)
            {
                ListViewItem item = CreateListViewItem(site);
                lvSites.Items.Add(item);
            }

            lvSites.EndUpdate();
        }

        private ListViewItem CreateListViewItem(SiteEntry site)
        {
            string statusText;
            Color color;
            GetSiteStatus(site, out statusText, out color);
            ListViewItem item = new ListViewItem(statusText);
            item.Tag = site;
            item.ForeColor = color;
            item.SubItems.Add(site.Name);
            item.SubItems.Add(string.IsNullOrEmpty(site.Engine) ? "ASP.NET" : site.Engine);
            item.SubItems.Add(site.Port.ToString());
            item.SubItems.Add(site.AutoStart ? "Yes" : "No");
            item.SubItems.Add(site.Root);
            item.ToolTipText = site.Root;
            return item;
        }

        private void statusTimer_Tick(object sender, EventArgs e)
        {
            RefreshAllStatus();
        }

        private void PollServiceStatus()
        {
            ManagerIpc.IpcResponse resp = ManagerIpcClient.TryGetStatus();
            if (resp != null && resp.Ok)
            {
                _serviceConnected = true;
                Dictionary<int, ManagerIpc.SiteStatusDto> map = new Dictionary<int, ManagerIpc.SiteStatusDto>();
                if (resp.Sites != null)
                {
                    foreach (ManagerIpc.SiteStatusDto dto in resp.Sites)
                    {
                        map[dto.Port] = dto;
                    }
                }
                _serviceStatuses = map;
            }
            else
            {
                _serviceConnected = false;
                _serviceStatuses = null;
            }
        }

        private bool IsSiteRunning(int port)
        {
            if (_serviceConnected && _serviceStatuses != null)
            {
                ManagerIpc.SiteStatusDto dto;
                if (_serviceStatuses.TryGetValue(port, out dto))
                {
                    return string.Equals(dto.State, "Running", StringComparison.OrdinalIgnoreCase);
                }
            }
            return ProcessSupervisor.IsRunning(port);
        }

        private void RefreshAllStatus()
        {
            PollServiceStatus();

            int runningCount = 0;
            int stoppedCount = 0;

            for (int i = 0; i < lvSites.Items.Count; i++)
            {
                ListViewItem item = lvSites.Items[i];
                SiteEntry site = item.Tag as SiteEntry;
                if (site == null) continue;

                string statusText;
                Color color;
                bool isRunning = GetSiteStatus(site, out statusText, out color);

                if (item.Text != statusText)
                {
                    item.Text = statusText;
                    item.ForeColor = color;
                }

                if (isRunning) runningCount++;
                else stoppedCount++;
            }

            lblStatusSummary.Text = string.Format("Total Sites: {0} | Running: {1} | Stopped: {2}",
                _config.Sites.Count, runningCount, stoppedCount);

            lblServiceStatus.Text = _serviceConnected
                ? "Manager Service: Running (Connected)"
                : ("Manager Service: " + ServiceControllerHelper.GetServiceStatusText());

            UpdateActionButtonsState();
        }

        /// <summary>Returns true when Hearth is running the site; also yields the list status text/colour.</summary>
        private bool GetSiteStatus(SiteEntry site, out string statusText, out Color color)
        {
            if (_serviceConnected && _serviceStatuses != null)
            {
                ManagerIpc.SiteStatusDto dto;
                if (_serviceStatuses.TryGetValue(site.Port, out dto))
                {
                    if (string.Equals(dto.State, "Running", StringComparison.OrdinalIgnoreCase))
                    {
                        statusText = "● Running";
                        color = Color.DarkGreen;
                        return true;
                    }
                    if (string.Equals(dto.State, "PortInUse", StringComparison.OrdinalIgnoreCase))
                    {
                        statusText = "⚠ Port in use";
                        color = Color.DarkOrange;
                        return false;
                    }
                    statusText = "○ Stopped";
                    color = Color.Maroon;
                    return false;
                }
            }

            if (ProcessSupervisor.IsRunning(site.Port))
            {
                statusText = "● Running";
                color = Color.DarkGreen;
                return true;
            }
            if (ProcessSupervisor.IsPortListening(site.Port))
            {
                statusText = "⚠ Port in use";
                color = Color.DarkOrange;
                return false;
            }
            statusText = "○ Stopped";
            color = Color.Maroon;
            return false;
        }

        private void UpdateActionButtonsState()
        {
            if (_selectedSite == null)
            {
                grpDetails.Enabled = false;
                grpActions.Enabled = false;
                return;
            }

            grpDetails.Enabled = true;
            grpActions.Enabled = true;

            bool isRunning = IsSiteRunning(_selectedSite.Port);
            btnStart.Enabled = !isRunning;
            btnStop.Enabled = isRunning;

            txtName.Enabled = !isRunning;
            cmbEngine.Enabled = !isRunning;
            numPort.Enabled = !isRunning;
            txtRoot.Enabled = !isRunning;
            btnBrowseRoot.Enabled = !isRunning;

            UpdateEngineUiState(!isRunning);
        }

        private void UpdateEngineUiState(bool canEdit)
        {
            string selectedEngine = cmbEngine.SelectedItem != null ? cmbEngine.SelectedItem.ToString() : "ASP.NET";
            bool isAspNet = string.Equals(selectedEngine, "ASP.NET", StringComparison.OrdinalIgnoreCase);

            if (isAspNet)
            {
                lblScript.Text = "Script / File:";
                txtScript.Enabled = false;
                txtScript.Text = string.Empty;
                lblExecutable.Text = "Executable:";
                txtExecutable.Enabled = false;
                txtExecutable.Text = string.Empty;
                btnBrowseExe.Enabled = false;
                chkAutoRestart.Enabled = false;
                chkAutoRestart.Checked = false;
            }
            else
            {
                txtScript.Enabled = canEdit;
                txtExecutable.Enabled = canEdit;
                btnBrowseExe.Enabled = canEdit;
                chkAutoRestart.Enabled = canEdit;

                if (string.Equals(selectedEngine, "Python", StringComparison.OrdinalIgnoreCase))
                {
                    lblScript.Text = "Script\r\n(e.g. app.py):";
                    lblExecutable.Text = "Python Exe (opt):";
                }
                else if (string.Equals(selectedEngine, "Node.js", StringComparison.OrdinalIgnoreCase))
                {
                    lblScript.Text = "Script\r\n(e.g. server.js):";
                    lblExecutable.Text = "Node Exe (opt):";
                }
                else if (string.Equals(selectedEngine, ".NET Core", StringComparison.OrdinalIgnoreCase))
                {
                    lblScript.Text = "Exe / Dll\r\n(e.g. App.exe):";
                    lblExecutable.Text = "Dotnet / Exe (opt):";
                }
                else if (string.Equals(selectedEngine, "PHP", StringComparison.OrdinalIgnoreCase))
                {
                    lblScript.Text = "Router\r\n(optional):";
                    lblExecutable.Text = "PHP Exe (opt):";
                }
                else
                {
                    lblScript.Text = "Arguments:";
                    lblExecutable.Text = "Executable Path:";
                }
            }
        }

        private void cmbEngine_SelectedIndexChanged(object sender, EventArgs e)
        {
            bool isRunning = _selectedSite != null && IsSiteRunning(_selectedSite.Port);
            UpdateEngineUiState(!isRunning);

            string selectedEngine = cmbEngine.SelectedItem != null ? cmbEngine.SelectedItem.ToString() : "ASP.NET";
            if (string.Equals(selectedEngine, "Python", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(txtScript.Text)) txtScript.Text = "app.py";
            }
            else if (string.Equals(selectedEngine, "Node.js", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(txtScript.Text)) txtScript.Text = "server.js";
            }
        }

        private void lvSites_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSites.SelectedItems.Count > 0)
            {
                _selectedSite = lvSites.SelectedItems[0].Tag as SiteEntry;
            }
            else
            {
                _selectedSite = null;
            }
            UpdateDetailsPanel(_selectedSite);
            UpdateActionButtonsState();
        }

        private void UpdateDetailsPanel(SiteEntry site)
        {
            if (site == null)
            {
                txtName.Text = string.Empty;
                cmbEngine.SelectedIndex = 0;
                numPort.Value = 8080;
                txtRoot.Text = string.Empty;
                txtScript.Text = string.Empty;
                txtExecutable.Text = string.Empty;
                chkAutoStart.Checked = false;
                chkAutoRestart.Checked = false;
                return;
            }

            txtName.Text = site.Name;

            string engine = string.IsNullOrEmpty(site.Engine) ? "ASP.NET" : site.Engine;
            int engineIdx = cmbEngine.FindStringExact(engine);
            cmbEngine.SelectedIndex = engineIdx >= 0 ? engineIdx : 0;

            numPort.Value = Math.Max(numPort.Minimum, Math.Min(numPort.Maximum, site.Port));
            txtRoot.Text = site.Root;
            txtScript.Text = site.Script ?? string.Empty;
            txtExecutable.Text = site.Executable ?? string.Empty;
            chkAutoStart.Checked = site.AutoStart;
            chkAutoRestart.Checked = site.AutoRestart;

            bool isRunning = IsSiteRunning(site.Port);
            UpdateEngineUiState(!isRunning);
        }

        private void btnAddSite_Click(object sender, EventArgs e)
        {
            int nextPort = 8080;
            while (true)
            {
                bool portTaken = false;
                foreach (SiteEntry s in _config.Sites)
                {
                    if (s.Port == nextPort)
                    {
                        portTaken = true;
                        break;
                    }
                }
                // Also skip ports already held by another application, otherwise the new
                // site appears "Running" (IsRunning falls back to port listening) and cannot be stopped.
                if (!portTaken && !ProcessSupervisor.IsPortListening(nextPort)) break;
                nextPort++;
            }

            SiteEntry newSite = new SiteEntry("Website " + nextPort, nextPort, "wwwroot", false, "ASP.NET");
            _config.Sites.Add(newSite);
            _config.Save();

            ListViewItem item = CreateListViewItem(newSite);
            lvSites.Items.Add(item);
            item.Selected = true;
            txtName.Focus();
            txtName.SelectAll();
        }

        private void btnBrowseRoot_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Select website application root directory";
                string currentAbs = ManagerConfig.ResolveRootAbsolute(txtRoot.Text.Trim());
                if (Directory.Exists(currentAbs))
                {
                    dialog.SelectedPath = currentAbs;
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    txtRoot.Text = ManagerConfig.FormatRootPath(dialog.SelectedPath);
                }
            }
        }

        private void btnBrowseExe_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Select Custom Executable / Runtime";
                dialog.Filter = "Executable & Scripts (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|All Files (*.*)|*.*";
                string current = txtExecutable.Text.Trim();
                if (!string.IsNullOrEmpty(current))
                {
                    string expanded = Environment.ExpandEnvironmentVariables(current);
                    if (File.Exists(expanded))
                    {
                        dialog.FileName = expanded;
                        dialog.InitialDirectory = Path.GetDirectoryName(expanded);
                    }
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    txtExecutable.Text = dialog.FileName;
                }
            }
        }

        private void btnSaveSite_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;

            string name = txtName.Text.Trim();
            string engine = cmbEngine.SelectedItem != null ? cmbEngine.SelectedItem.ToString() : "ASP.NET";
            int port = (int)numPort.Value;
            string root = ManagerConfig.FormatRootPath(txtRoot.Text.Trim());
            string script = txtScript.Text.Trim();
            string exe = txtExecutable.Text.Trim();
            bool autoStart = chkAutoStart.Checked;
            bool autoRestart = chkAutoRestart.Checked;

            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show(this, "Site name cannot be empty.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Check if port conflicts with another site entry
            foreach (SiteEntry s in _config.Sites)
            {
                if (s != _selectedSite && s.Port == port)
                {
                    MessageBox.Show(this, "Port " + port + " is already assigned to site '" + s.Name + "'. Each site must have a unique port.",
                        "Port Conflict", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            // Warn (but still allow saving) if another application already holds the port.
            // numPort is disabled while this site is running, so a listening port then is the site itself.
            if (numPort.Enabled && ProcessSupervisor.IsPortListening(port))
            {
                MessageBox.Show(this, "Port " + port + " is already in use by another application." + Environment.NewLine +
                    "The configuration will be saved, but this site will not be able to start on this port.",
                    "Port In Use", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            // If anything that defines the running process changes, stop whatever Hearth may still
            // have running for the old settings first. Otherwise the old process (e.g. PHP on the
            // old port) is left orphaned and invisible in the list.
            bool processSettingsChanged =
                _selectedSite.Port != port ||
                !string.Equals(_selectedSite.Engine ?? "", engine, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_selectedSite.Root ?? "", root, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_selectedSite.Script ?? "", script, StringComparison.Ordinal) ||
                !string.Equals(_selectedSite.Executable ?? "", exe, StringComparison.OrdinalIgnoreCase);
            if (processSettingsChanged)
            {
                if (_serviceConnected)
                {
                    ManagerIpcClient.TryStopSiteForReconfig(_selectedSite.Port);
                }
                else
                {
                    ProcessSupervisor.StopSite(_selectedSite.Port);
                }
            }

            _selectedSite.Name = name;
            _selectedSite.Engine = engine;
            _selectedSite.Port = port;
            _selectedSite.Root = root;
            _selectedSite.Script = script;
            _selectedSite.Executable = exe;
            _selectedSite.AutoStart = autoStart;
            _selectedSite.AutoRestart = autoRestart;
            _config.Save();

            if (_serviceConnected)
            {
                ManagerIpcClient.TryReload();
            }

            txtRoot.Text = root;

            if (lvSites.SelectedItems.Count > 0)
            {
                ListViewItem item = lvSites.SelectedItems[0];
                item.SubItems[1].Text = name;
                item.SubItems[2].Text = engine;
                item.SubItems[3].Text = port.ToString();
                item.SubItems[4].Text = autoStart ? "Yes" : "No";
                item.SubItems[5].Text = root;
                item.ToolTipText = root;
            }

            MessageBox.Show(this, "Site configuration saved.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshAllStatus();
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;

            string err = null;
            bool ok;
            Cursor = Cursors.WaitCursor;
            try
            {
                ManagerConfig.SetManuallyStopped(_selectedSite.Port, false);
                if (_serviceConnected && ManagerIpcClient.TryStartSite(_selectedSite.Port, out ok, out err))
                {
                    // Handled by Windows Service over IPC
                }
                else
                {
                    ok = ProcessSupervisor.StartSite(_selectedSite, out err);
                }
            }
            finally { Cursor = Cursors.Default; }

            if (!ok)
            {
                MessageBox.Show(this, "Failed to start site '" + _selectedSite.Name + "':" + Environment.NewLine + (err ?? "Unknown error"),
                    "Start Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshAllStatus();
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;

            Cursor = Cursors.WaitCursor;
            try
            {
                // Persist manual stop immediately so the service watchdog cannot restart it mid-stop.
                ManagerConfig.SetManuallyStopped(_selectedSite.Port, true);

                bool ok;
                string err;
                if (_serviceConnected && ManagerIpcClient.TryStopSite(_selectedSite.Port, out ok, out err))
                {
                    // Handled by Windows Service over IPC
                }
                else
                {
                    ProcessSupervisor.StopSite(_selectedSite.Port);
                }
            }
            finally { Cursor = Cursors.Default; }

            RefreshAllStatus();
        }

        private void btnBrowse_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;
            if (!IsSiteRunning(_selectedSite.Port))
            {
                if (MessageBox.Show(this, "The server is currently stopped. Open browser anyway?",
                    "Server Stopped", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    return;
                }
            }
            ProcessSupervisor.OpenBrowser(_selectedSite.Port);
        }

        private void btnOpenFolder_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;
            ProcessSupervisor.OpenFolder(_selectedSite.Root);
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (_selectedSite == null) return;

            if (IsSiteRunning(_selectedSite.Port))
            {
                MessageBox.Show(this, "Please stop the server before deleting this site entry.",
                    "Site is Running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DialogResult confirm = MessageBox.Show(this,
                "Are you sure you want to remove site entry '" + _selectedSite.Name + "' (Port " + _selectedSite.Port + ")?" + Environment.NewLine + Environment.NewLine + "(Note: files on disk will NOT be deleted)",
                "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (confirm == DialogResult.Yes)
            {
                int deletedPort = _selectedSite.Port;
                _config.Sites.Remove(_selectedSite);
                _config.Save();

                // Make sure nothing Hearth started for this port survives the entry being removed.
                if (_serviceConnected)
                {
                    ManagerIpcClient.TryStopSiteForReconfig(deletedPort);
                    ManagerIpcClient.TryReload();
                }
                else
                {
                    ProcessSupervisor.StopSite(deletedPort);
                    ManagerConfig.SetManuallyStopped(deletedPort, false);
                }

                if (lvSites.SelectedItems.Count > 0)
                {
                    lvSites.Items.Remove(lvSites.SelectedItems[0]);
                }

                if (lvSites.Items.Count > 0)
                {
                    lvSites.Items[0].Selected = true;
                }
                else
                {
                    _selectedSite = null;
                    UpdateDetailsPanel(null);
                    UpdateActionButtonsState();
                }

                RefreshAllStatus();
            }
        }

        private void btnStartAll_Click(object sender, EventArgs e)
        {
            List<string> errors = new List<string>();
            Cursor = Cursors.WaitCursor;
            try
            {
                if (!(_serviceConnected && ManagerIpcClient.TryStartAll(out errors)))
                {
                    ManagerConfig.ClearManualStops();
                    ProcessSupervisor.StartAll(_config.Sites, false, errors);
                }
            }
            finally { Cursor = Cursors.Default; }
            RefreshAllStatus();
            if (errors.Count > 0)
            {
                MessageBox.Show(this, "Some sites could not be started:" + Environment.NewLine + Environment.NewLine +
                    string.Join(Environment.NewLine + Environment.NewLine, errors.ToArray()),
                    "Start All", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void btnStopAll_Click(object sender, EventArgs e)
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                if (!(_serviceConnected && ManagerIpcClient.TryStopAll()))
                {
                    foreach (SiteEntry s in _config.Sites)
                    {
                        ManagerConfig.SetManuallyStopped(s.Port, true);
                    }
                    ProcessSupervisor.StopAll(_config.Sites);
                }
            }
            finally { Cursor = Cursors.Default; }
            RefreshAllStatus();
        }

        private void btnServiceSetup_Click(object sender, EventArgs e)
        {
            using (ServiceSetupForm form = new ServiceSetupForm())
            {
                form.ShowDialog(this);
            }
            RefreshAllStatus();
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            RefreshAllStatus();
        }

        private void btnPathSetup_Click(object sender, EventArgs e)
        {
            using (SystemPathSetupForm form = new SystemPathSetupForm())
            {
                form.ShowDialog(this);
            }
        }

        private void trayIcon_DoubleClick(object sender, EventArgs e)
        {
            RestoreFromTray();
        }

        private void menuOpenDashboard_Click(object sender, EventArgs e)
        {
            RestoreFromTray();
        }

        private void RestoreFromTray()
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.BringToFront();
            this.Activate();
        }

        private void menuExit_Click(object sender, EventArgs e)
        {
            _isClosingExplicit = true;
            this.Close();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_isClosingExplicit && e.CloseReason == CloseReason.UserClosing && !_serviceConnected)
            {
                // Standalone (non-service) mode: check if any servers are running
                bool anyRunning = false;
                foreach (SiteEntry s in _config.Sites)
                {
                    if (ProcessSupervisor.IsRunning(s.Port))
                    {
                        anyRunning = true;
                        break;
                    }
                }

                if (anyRunning)
                {
                    string message = "One or more web server instances are currently running." + Environment.NewLine + Environment.NewLine +
                        "[Yes]  Minimize to System Tray and keep servers running." + Environment.NewLine +
                        "[No]   Stop all running servers and exit completely." + Environment.NewLine +
                        "[Cancel] Stay on this window.";

                    DialogResult choice = MessageBox.Show(this,
                        message,
                        "Servers Running", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

                    if (choice == DialogResult.Yes)
                    {
                        e.Cancel = true;
                        this.Hide();
                        trayIcon.ShowBalloonTip(2000, "Hearth Manager", "Servers are still running in the background.", ToolTipIcon.Info);
                        return;
                    }
                    else if (choice == DialogResult.No)
                    {
                        ProcessSupervisor.StopAll(_config.Sites);
                    }
                    else
                    {
                        e.Cancel = true;
                        return;
                    }
                }
            }

            if (_windowSaveTimer != null)
            {
                if (_windowSaveTimer.Enabled)
                {
                    _windowSaveTimer.Stop();
                    SaveWindowLayout();
                }
                _windowSaveTimer.Dispose();
                _windowSaveTimer = null;
            }

            trayIcon.Visible = false;
        }

        private void WindowSaveTimer_Tick(object sender, EventArgs e)
        {
            _windowSaveTimer.Stop();
            SaveWindowLayout();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            TriggerWindowSaveCountdown();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            TriggerWindowSaveCountdown();
        }

        private void TriggerWindowSaveCountdown()
        {
            if (!_isLoaded) return;
            if (this.WindowState == FormWindowState.Minimized) return;

            // When user continues adjusting location/size, cancel countdown and re-launch 3s timer
            if (_windowSaveTimer != null)
            {
                _windowSaveTimer.Stop();
                _windowSaveTimer.Start();
            }
        }

        public static string GetAppDirectory()
        {
            return ManagerConfig.GetAppDirectory();
        }

        private static string WindowLayoutFilePath()
        {
            return Path.Combine(GetAppDirectory(), "window_layout.txt");
        }

        private void LoadWindowLayout()
        {
            try
            {
                string path = WindowLayoutFilePath();
                if (!File.Exists(path)) return;

                string[] lines = File.ReadAllLines(path);
                int x = this.Location.X;
                int y = this.Location.Y;
                int width = this.Width;
                int height = this.Height;
                FormWindowState state = FormWindowState.Normal;
                bool hasX = false, hasY = false, hasW = false, hasH = false;

                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int parsed;
                    if (string.Equals(key, "X", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out parsed))
                    {
                        x = parsed;
                        hasX = true;
                    }
                    else if (string.Equals(key, "Y", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out parsed))
                    {
                        y = parsed;
                        hasY = true;
                    }
                    else if (string.Equals(key, "Width", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out parsed))
                    {
                        width = Math.Max(this.MinimumSize.Width, parsed);
                        hasW = true;
                    }
                    else if (string.Equals(key, "Height", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out parsed))
                    {
                        height = Math.Max(this.MinimumSize.Height, parsed);
                        hasH = true;
                    }
                    else if (string.Equals(key, "WindowState", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(val, "Maximized", StringComparison.OrdinalIgnoreCase))
                        {
                            state = FormWindowState.Maximized;
                        }
                    }
                }

                if (hasX && hasY && hasW && hasH)
                {
                    Rectangle targetRect = new Rectangle(x, y, width, height);
                    bool isVisible = false;
                    foreach (Screen screen in Screen.AllScreens)
                    {
                        if (screen.WorkingArea.IntersectsWith(targetRect))
                        {
                            isVisible = true;
                            break;
                        }
                    }

                    if (isVisible)
                    {
                        this.StartPosition = FormStartPosition.Manual;
                        this.Location = new Point(x, y);
                        this.Size = new Size(width, height);
                    }
                }

                if (state == FormWindowState.Maximized)
                {
                    this.WindowState = FormWindowState.Maximized;
                }
            }
            catch
            {
                // Fallback gracefully
            }
        }

        private void SaveWindowLayout()
        {
            try
            {
                if (this.WindowState == FormWindowState.Minimized) return;

                int x, y, width, height;
                string state = (this.WindowState == FormWindowState.Maximized) ? "Maximized" : "Normal";

                if (this.WindowState == FormWindowState.Maximized)
                {
                    Rectangle restore = this.RestoreBounds;
                    x = restore.X;
                    y = restore.Y;
                    width = restore.Width;
                    height = restore.Height;
                }
                else
                {
                    x = this.Location.X;
                    y = this.Location.Y;
                    width = this.Size.Width;
                    height = this.Size.Height;
                }

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("# Hearth Multi-Site Manager - Window Layout State");
                sb.AppendLine("# Automatically saved after 3 seconds of position/size inactivity.");
                sb.AppendLine("X=" + x);
                sb.AppendLine("Y=" + y);
                sb.AppendLine("Width=" + width);
                sb.AppendLine("Height=" + height);
                sb.AppendLine("WindowState=" + state);

                File.WriteAllText(WindowLayoutFilePath(), sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch
            {
                // Best effort
            }
        }

        public static Icon LoadAppIcon()
        {
            try
            {
                string dir = GetAppDirectory();

                string iconPath = Path.Combine(dir, "hearth.ico");
                if (File.Exists(iconPath))
                {
                    return new Icon(iconPath);
                }

                string fallbackPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hearth.ico");
                if (File.Exists(fallbackPath))
                {
                    return new Icon(fallbackPath);
                }

                string exePath = Application.ExecutablePath;
                if (File.Exists(exePath))
                {
                    Icon extracted = Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null) return extracted;
                }
            }
            catch { }
            return null;
        }
    }
}
