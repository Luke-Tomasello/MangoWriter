/*
 * MangoWriter
 * Copyright (C) 2025-2026 Luke Tomasello <luke@tomasello.com>
 *
 * This file is part of MangoWriter.
 *
 * MangoWriter is free software: you can redistribute it and/or modify it under
 * the terms of the GNU General Public License as published by the Free Software
 * Foundation, either version 3 of the License, or (at your option) any later
 * version.
 *
 * MangoWriter is distributed in the hope that it will be useful, but WITHOUT ANY
 * WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
 * A PARTICULAR PURPOSE. See the GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License along with
 * MangoWriter. If not, see <https://www.gnu.org/licenses/>.
 *
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

// Backup.cs
// MangoWriter – Auto-backup (single, overwrite-only, on-change)
// - UI-thread timer; encrypt on UI thread; background atomic write
// - Settings (User scope):
//     AutoBackup.Enabled            : "true"/"false"
//     AutoBackup.FrequencyMinutes   : integer minutes (default 10)
//     AutoBackup.Folder             : folder path (default %APPDATA%\MangoWriter\Backups)
// - Call AutoBackup.Initialize(...) once (e.g., on app startup), then AutoBackup.RefreshState().
// - The Admin menu toggles AutoBackup.Enabled via AppSettings, then calls RefreshState().
// - Use AutoBackup.ShowConfigureDialog(owner) when the toggle is turned on.

using System.Security.Cryptography;
using System.Text;
using static MangoWriter.MainForm;

namespace MangoWriter
{
    public static class AutoBackup
    {
        // ── Settings keys ─────────────────────────────────────────────────────────
        private const string EnableKey = "AutoBackup.Enabled";
        private const string FreqKey = "AutoBackup.FrequencyMinutes";
        private const string FolderKey = "AutoBackup.Folder";

        // ── Defaults ──────────────────────────────────────────────────────────────
        private const int DefaultMinutes = 10;

        // %APPDATA%\MangoWriter\Backups
        private static readonly string DefaultFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MangoWriter", "Backups");

        // ── Runtime state ─────────────────────────────────────────────────────────
        private static System.Windows.Forms.Timer? _timer;
        private static IEditorContext? _ctx;
        private static bool _enabled;
        private static int _minutes;
        private static string _folder = DefaultFolder;

        private static bool _busy; // simple guard against re-entrancy
        private static string? _lastHash; // last backed-up content hash
        private static string? _lastBackedName; // last backed-up file name (basename.ext)
        private static string? _lastBackedSourcePath;

        // ── Public API ────────────────────────────────────────────────────────────

        public static void Initialize(IEditorContext context)
        {
            _ctx = context ?? throw new ArgumentNullException(nameof(context));
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Tick += OnTick;
            }

            RefreshState();
        }

        /// <summary>Re-reads settings and starts/stops the timer accordingly.</summary>
        public static void RefreshState()
        {
            // Read settings (fail-safe defaults)
            _enabled = ReadEnabled();
            _minutes = Math.Max(1, ReadFrequencyMinutes()); // clamp to ≥1 minute
            _folder = ReadFolder();

            if (_enabled)
            {
                EnsureDirectory(_folder);
                if (_timer != null)
                {
                    _timer.Interval = Math.Max(60_000, _minutes * 60_000); // ms
                    _timer.Start();
                }
            }
            else
            {
                _timer?.Stop();
            }
        }

        /// <summary>Opens the config dialog. On OK, saves settings and RefreshState().</summary>
        // AutoBackup.cs
        public static bool ShowConfigureDialog(IWin32Window owner)
        {
            using var dlg = new AutoBackupDialog();
            dlg.StartPosition = FormStartPosition.CenterParent;
            return dlg.ShowDialog(owner) == DialogResult.OK;
        }

        // ── Timer tick ────────────────────────────────────────────────────────────

        /// <summary>
        /// Timer callback for Automatic Backups. Decides whether to perform a backup on this tick
        /// and, if so, encrypts on the UI thread and writes the backup atomically on a worker.
        /// </summary>
        /// <remarks>
        /// Decision rules (in order):
        /// 1) Cheap guards – return immediately when:
        ///    - AutoBackup is disabled, context is null, or a previous backup is still in progress (_busy).
        ///    - The UI is locked, session credentials are not established, or the editor text is empty/whitespace.
        /// 
        /// 2) Safety (path-collision / recursion guards) – return when:
        ///    - The intended backup target path equals the current document’s path (would overwrite the live file).
        ///    - The current document resides anywhere under the configured backup folder (don’t “back up a backup”).
        /// 
        /// 3) Trigger conditions – perform a backup if and only if:
        ///    - Baseline on source change: the current document’s *full path* differs from the last backed source path
        ///      (newly opened file or “Save As”). This triggers one baseline backup even if the editor is not dirty.
        ///    - OR content change: the editor is dirty *and* either the content hash or the effective backup name differs
        ///      from the last backed markers (_lastHash / _lastBackedName).
        ///    - If neither condition is true, return without hashing or I/O.
        /// 
        /// 4) Naming – the backup file name is built consistently:
        ///    - If the source has an extension, preserve it; otherwise append “.mwe”.
        ///    - This ensures stable comparisons against _lastBackedName across ticks.
        /// 
        /// 5) Execution model:
        ///    - UI thread: set _busy, optionally show a transient status (“Backing up {name}”), and perform encryption.
        ///    - Worker thread: write using AtomicWrite (temp file + replace) for crash-safe updates.
        ///    - UI thread (via PostToUI): on success, update _lastHash, _lastBackedName, and _lastBackedSourcePath,
        ///      then clear _busy. On failure, remain silent per spec and clear _busy.
        /// 
        /// Notes:
        /// - Hashing is avoided unless we have reason to back up (source changed or editor is dirty).
        /// - Collision guards prevent accidental overwrites and recursive backups within the backup folder.
        /// </remarks>
        private static void OnTick(object? sender, EventArgs e)
        {
            if (!_enabled || _ctx == null || _busy)
                return;

            // ---- Cheap pre-checks ----
            if (_ctx.IsLocked()) return;
            if (!_ctx.HasCredentials()) return;

            string? text = _ctx.GetText();
            if (string.IsNullOrWhiteSpace(text)) return;

            // ---- Safety: avoid path collisions / recursive backups ----
            string? currentPath = _ctx.GetFileName();   // may be null (Untitled)
            string backupFolder = ReadFolder();

            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                string intendedBackupPath = BuildIntendedBackupPath(currentPath, backupFolder);

                // (1) If the backup target equals the live doc path, bail.
                if (IsSamePath(currentPath, intendedBackupPath))
                    return;

                // (2) If the live doc resides inside the backup folder, bail (don't back up a backup).
                if (IsUnderDirectory(currentPath, backupFolder))
                    return;
            }

            // ---- Decide if this tick should back up ----
            // Detect source change (baseline backup trigger) using full path equivalence.
            bool sourceChanged;
            if (string.IsNullOrWhiteSpace(currentPath))
                sourceChanged = !string.IsNullOrWhiteSpace(_lastBackedSourcePath);
            else if (string.IsNullOrWhiteSpace(_lastBackedSourcePath))
                sourceChanged = true;
            else
                sourceChanged = !IsSamePath(currentPath, _lastBackedSourcePath);

            bool dirty = _ctx.IsDirty();

            // If neither the source changed nor the doc is dirty, there's nothing to do (skip hashing).
            if (!sourceChanged && !dirty)
                return;

            // Build the backup file name consistently (preserve ext if present, else add .mwe)
            string name = Path.GetFileName(BuildIntendedBackupPath(currentPath, backupFolder));

            // Compute hash only when needed; baseline captures the current content hash for future diffs.
            string hash = HashUtf8(text);

            if (!sourceChanged && dirty)
            {
                // Dirty, but only back up if content/name actually changed for this file.
                if (hash == _lastHash &&
                    string.Equals(name, _lastBackedName, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            // If sourceChanged == true, we proceed with a baseline backup regardless of dirty state.

            // ---- Encrypt on UI thread (by design) ----
            byte[] encrypted;
            try
            {
                _busy = true;
                if (_ctx.IsStatusReady())
                    _ctx.SetStatusText($"Backing up {name}", temporary: true, StatusMode.Information);

                encrypted = CryptoWrapper.Encrypt(text); // 🔐 UI-thread encryption
            }
            catch
            {
                _busy = false;
                return; // stay quiet; next tick can retry
            }

            // ---- Write on background (atomic replace) ----
            string backupPath = BuildIntendedBackupPath(currentPath, _folder);
            _ = ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                try
                {
                    EnsureDirectory(_folder);
                    AtomicWrite(backupPath, encrypted); // temp+replace for safety

                    // On success, update “last” markers back on UI thread.
                    _ctx?.PostToUI(() =>
                    {
                        _lastHash = hash;
                        _lastBackedName = name;
                        _lastBackedSourcePath = currentPath; // <-- you said you'll add this field
                    });
                }
                catch
                {
                    // Optional: one-time warning policy could be added; remain silent per spec.
                }
                finally
                {
                    _ctx?.PostToUI(() => _busy = false);
                }
            }, null);
        }


        // ── Helpers ───────────────────────────────────────────────────────────────

        public static bool ReadEnabled()
        {
            try
            {
                var s = AppSettings.Get(EnableKey, SaveLocation.User);
                return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static int ReadFrequencyMinutes()
        {
            try
            {
                var s = AppSettings.Get(FreqKey, SaveLocation.User);
                if (int.TryParse(s, out int m) && m > 0) return m;
            }
            catch
            {
            }

            return DefaultMinutes;
        }

        private static string ReadFolder()
        {
            try
            {
                var s = AppSettings.Get(FolderKey, SaveLocation.User);
                if (!string.IsNullOrWhiteSpace(s)) return s!;
            }
            catch
            {
            }

            return DefaultFolder;
        }

        private static void EnsureDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
        }

        private static string HashUtf8(string text)
        {
            using var sha = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes(text);
            var hash = sha.ComputeHash(bytes);
            return Convert.ToHexString(hash); // .NET 5+
        }

        /// <summary>Atomic file write: write temp, then replace target.</summary>
        private static void AtomicWrite(string targetPath, byte[] data)
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(dir))
                throw new IOException("Invalid backup path.");

            string tmp = Path.Combine(dir, Path.GetFileName(targetPath) + ".tmp");

            // Write temp first
            File.WriteAllBytes(tmp, data);

            if (File.Exists(targetPath))
            {
                // Replace in place (preserves ACLs; no backup copy)
                File.Replace(tmp, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmp, targetPath);
            }
        }
        private static string BuildIntendedBackupPath(string? currentPath, string backupFolder)
        {
            // If we have a filename, use its basename (with extension if present).
            // If no filename (Untitled), default to "Untitled.mwe".
            string name = !string.IsNullOrWhiteSpace(currentPath)
                ? Path.GetFileName(currentPath)
                : "Untitled.mwe";

            // If no extension, append .mwe (so Untitled => Untitled.mwe).
            if (string.IsNullOrWhiteSpace(Path.GetExtension(name)))
                name += ".mwe";

            return Path.Combine(backupFolder, name);
        }

        private static string NormalizePath(string path)
        {
            // Full path, no trailing separators; Windows path case-insensitive compare
            var full = Path.GetFullPath(path);
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsSamePath(string a, string b)
        {
            return string.Equals(NormalizePath(a), NormalizePath(b),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUnderDirectory(string childPath, string parentDir)
        {
            var child = NormalizePath(childPath);
            var parent = NormalizePath(parentDir);

            // parent == child (directory opened as file) or parent is a prefix + separator
            if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) return true;
            return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Dialog – reads/writes settings, nothing fancy.
    // Invoke from Admin → Automatic Backups (when checked/enabled).
    // ─────────────────────────────────────────────────────────────────────────────
    internal sealed class AutoBackupDialog : Form
    {
        private readonly Label lblFreq = new Label { Text = "Frequency (minutes):", AutoSize = true };
        private readonly NumericUpDown nudMinutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 10, Width = 80 };
        private readonly CheckBox chkEnable = new CheckBox { Text = "Enable automatic backups", AutoSize = true };

        private readonly Label lblFolder = new Label { Text = "Backup folder:", AutoSize = true };
        private readonly TextBox txtFolder = new TextBox { Width = 320 };
        private readonly Button btnBrowse = new Button { Text = "Browse..." };

        private readonly Button btnOK = new Button { Text = "OK", DialogResult = DialogResult.OK };
        private readonly Button btnCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };

        public AutoBackupDialog()
        {
            Text = "Automatic Backups";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, AutoSize = true };

            // NEW: enable row at top
            var rowEnable = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true };
            rowEnable.Controls.Add(chkEnable);

            var rowFreq = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true };
            rowFreq.Controls.Add(lblFreq);
            rowFreq.Controls.Add(nudMinutes);

            var rowFolder = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
            rowFolder.Controls.Add(lblFolder);
            rowFolder.Controls.Add(txtFolder);
            rowFolder.Controls.Add(btnBrowse);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(0, 10, 0, 0) };
            buttons.Controls.AddRange(new Control[] { btnOK, btnCancel });

            // NEW: add rowEnable first
            flow.Controls.Add(rowEnable);
            flow.Controls.Add(rowFreq);
            flow.Controls.Add(rowFolder);
            flow.Controls.Add(buttons);
            Controls.Add(flow);

            Load += (_, __) => LoadFromSettings();
            btnBrowse.Click += (_, __) => BrowseFolder();
            btnOK.Click += (_, __) => SaveToSettings();
        }

        private void LoadFromSettings()
        {
            try
            {
                // Enabled (NEW)
                var enabledStr = AppSettings.Get("AutoBackup.Enabled", SaveLocation.User);
                chkEnable.Checked = string.Equals(enabledStr, "true", StringComparison.OrdinalIgnoreCase);

                // Frequency (existing)
                var minutesStr = AppSettings.Get("AutoBackup.FrequencyMinutes", SaveLocation.User);
                if (int.TryParse(minutesStr, out int m) && m > 0)
                    nudMinutes.Value = Math.Min(Math.Max(m, 1), 1440);

                // Folder (existing)
                var folder = AppSettings.Get("AutoBackup.Folder", SaveLocation.User);
                txtFolder.Text = string.IsNullOrWhiteSpace(folder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MangoWriter", "Backups")
                    : folder;
            }
            catch
            {
                // sensible defaults
                chkEnable.Checked = false;
                nudMinutes.Value = 10;
                txtFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MangoWriter", "Backups");
            }
        }

        private void SaveToSettings()
        {
            try
            {
                // Enabled (NEW)
                AppSettings.Set("AutoBackup.Enabled", chkEnable.Checked ? "true" : "false", SaveLocation.User);

                // Frequency + Folder (existing)
                AppSettings.Set("AutoBackup.FrequencyMinutes", ((int)nudMinutes.Value).ToString(), SaveLocation.User);
                AppSettings.Set("AutoBackup.Folder", txtFolder.Text ?? string.Empty, SaveLocation.User);
            }
            catch
            {
                /* silent per app style */
            }
        }


        private void BrowseFolder()
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select backup folder",
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(txtFolder.Text)
                    ? txtFolder.Text
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MangoWriter", "Backups")
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                txtFolder.Text = dlg.SelectedPath;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Minimal context contract (wire these to your MainForm / editor / status bar).
    // If you already have equivalents, adapt AutoBackup to call those instead.
    // ─────────────────────────────────────────────────────────────────────────────
    public interface IEditorContext
    {
        bool HasCredentials(); // session creds established (password/keyfile)
        bool IsLocked(); // true if fake/real lock screens are active
        string? GetText(); // current editor plaintext
        string? GetFileName(); // current document filename (may be null/untitled)

        bool IsStatusReady(); // true if low-priority status can be shown
        public bool IsDirty(); // Is the editor document dirty?
        void SetStatusText(string? text = null, bool temporary = false, StatusMode mode = StatusMode.Normal);

        // Post back to UI thread (no-op if already on UI)
        void PostToUI(Action action);
    }

    public partial class MainForm
    {
        // MainForm.cs (or wherever your Admin menu handler lives)
        // MainForm.cs
        private void OnAutoBackupConfigureClick(object sender, EventArgs e)
        {
            try
            {
                bool ok = AutoBackup.ShowConfigureDialog(this);
                if (ok)
                {
                    // Apply whatever the dialog saved (including Enabled flag)
                    AutoBackup.RefreshState();

                    // Optional: status message based on new state
                    bool enabled = AutoBackup.ReadEnabled();
                    SetStatusText(enabled
                            ? "Automatic backups enabled."
                            : "Automatic backups disabled.",
                        temporary: true,
                        mode: enabled ? StatusMode.Information : StatusMode.Normal);
                }
                // If Cancel, do nothing (no silent enable/disable)
            }
            catch
            {
                SetStatusText("Failed to update Automatic Backups.", temporary: true, StatusMode.Warning);
            }
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// Notes for wiring:
// 1) At app startup:
//      AutoBackup.Initialize(new MainFormEditorContext(this)); // implement IEditorContext
//      AutoBackup.RefreshState();
// 2) Admin → Automatic Backups (checkable):
//      AppSettings.Set("AutoBackup.Enabled", isChecked ? "true" : "false", SaveLocation.User);
//      AutoBackup.RefreshState();
//      if (isChecked) AutoBackup.ShowConfigureDialog(this);
// 3) The backup file path is:  <Folder>\<CurrentFileName>.mwe   (overwrites)
// 4) The write is atomic; encryption is done on the UI thread as requested.
// ─────────────────────────────────────────────────────────────────────────────
