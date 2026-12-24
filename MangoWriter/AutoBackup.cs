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

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace MangoWriter
{
    // What AutoBackup needs from the editor, kept narrow so the service stays testable and decoupled
    // from the window (ported from the Windows edition's IEditorContext).
    public interface IEditorContext
    {
        bool IsLocked();            // session locked (no lock feature yet in MW2 -> always false)
        bool HasCredentials();      // a password/key is established, so Encrypt can run
        bool IsDirty();             // the live editor text differs from the last saved state
        string? GetText();          // the live editor text
        string? GetFilePath();      // the current document's full path, or null when Untitled
        void SetTransientStatus(string message);
        void PostToUI(Action action);
    }

    // Periodically writes an ENCRYPTED copy of the open document to a backups folder so a crash does not
    // lose work. One rolling file per document (atomic overwrite) — never plaintext, never a timestamped
    // history. Opt-in; configured from Admin -> Automatic Backups. Ported from MWS AutoBackup.
    public static class AutoBackup
    {
        private const string EnableKey = "AutoBackup.Enabled";
        private const string FreqKey = "AutoBackup.FrequencyMinutes";
        private const string FolderKey = "AutoBackup.Folder";

        public const int DefaultMinutes = 10;

        public static string DefaultFolder { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangoWriter", "Backups");

        private static DispatcherTimer? _timer;
        private static IEditorContext? _ctx;
        private static bool _enabled;
        private static int _minutes;
        private static string _folder = DefaultFolder;

        private static bool _busy;                  // re-entrancy guard
        private static string? _lastHash;           // last backed-up content hash
        private static string? _lastBackedName;     // last backed-up file name (basename.ext)
        private static string? _lastBackedSourcePath;

        // ---- lifecycle ----

        public static void Initialize(IEditorContext context)
        {
            _ctx = context ?? throw new ArgumentNullException(nameof(context));
            if (_timer == null)
            {
                _timer = new DispatcherTimer();
                _timer.Tick += (_, _) => OnTick();
            }
            RefreshState();
        }

        // Re-reads settings and starts/stops the timer accordingly.
        public static void RefreshState()
        {
            _enabled = ReadEnabled();
            _minutes = Math.Max(1, ReadFrequencyMinutes()); // >= 1 minute
            _folder = ReadFolder();

            if (_timer == null) return;
            if (_enabled)
            {
                EnsureDirectory(_folder);
                _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(60_000, _minutes * 60_000));
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }

        // ---- settings (shared with the configure dialog) ----

        public static bool ReadEnabled()
        {
            try { return string.Equals(AppSettings.Get(EnableKey, SaveLocation.User), "true", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static int ReadFrequencyMinutes()
        {
            try
            {
                if (int.TryParse(AppSettings.Get(FreqKey, SaveLocation.User), out int m) && m > 0) return m;
            }
            catch { /* fall through */ }
            return DefaultMinutes;
        }

        public static string ReadFolder()
        {
            try
            {
                var s = AppSettings.Get(FolderKey, SaveLocation.User);
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            catch { /* fall through */ }
            return DefaultFolder;
        }

        // Persists settings and restarts the timer to match.
        public static void SaveSettings(bool enabled, int minutes, string folder)
        {
            AppSettings.Set(EnableKey, enabled ? "true" : "false", SaveLocation.User);
            AppSettings.Set(FreqKey, Math.Max(1, minutes).ToString(), SaveLocation.User);
            AppSettings.Set(FolderKey, string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder, SaveLocation.User);
            RefreshState();
        }

        // ---- timer tick ----

        private static void OnTick()
        {
            if (!_enabled || _ctx == null || _busy) return;

            // Cheap pre-checks.
            if (_ctx.IsLocked()) return;
            if (!_ctx.HasCredentials()) return;

            string? text = _ctx.GetText();
            if (string.IsNullOrWhiteSpace(text)) return;

            // Safety: never overwrite the live file, never back up a file already inside the backup folder.
            string? currentPath = _ctx.GetFilePath();
            string backupFolder = ReadFolder();
            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                string intended = BuildIntendedBackupPath(currentPath, backupFolder);
                if (IsSamePath(currentPath, intended)) return;
                if (IsUnderDirectory(currentPath, backupFolder)) return;
            }

            // Decide: baseline on source change (new file / Save As), else only when dirty AND changed.
            bool sourceChanged;
            if (string.IsNullOrWhiteSpace(currentPath))
                sourceChanged = !string.IsNullOrWhiteSpace(_lastBackedSourcePath);
            else if (string.IsNullOrWhiteSpace(_lastBackedSourcePath))
                sourceChanged = true;
            else
                sourceChanged = !IsSamePath(currentPath, _lastBackedSourcePath);

            bool dirty = _ctx.IsDirty();
            if (!sourceChanged && !dirty) return;

            string name = Path.GetFileName(BuildIntendedBackupPath(currentPath, backupFolder));
            string hash = HashUtf8(text);

            if (!sourceChanged && dirty)
            {
                if (hash == _lastHash &&
                    string.Equals(name, _lastBackedName, StringComparison.OrdinalIgnoreCase))
                    return; // nothing actually changed for this file
            }

            // Encrypt on the UI thread (uses the already-derived session key; fast, never plaintext).
            byte[] encrypted;
            try
            {
                _busy = true;
                _ctx.SetTransientStatus($"Backing up {name}");
                encrypted = CryptoWrapper.Encrypt(text);
            }
            catch
            {
                _busy = false;
                return; // stay quiet; next tick can retry
            }

            string backupPath = BuildIntendedBackupPath(currentPath, _folder);
            _ = Task.Run(() =>
            {
                try
                {
                    EnsureDirectory(_folder);
                    AtomicWrite(backupPath, encrypted);
                    _ctx?.PostToUI(() =>
                    {
                        _lastHash = hash;
                        _lastBackedName = name;
                        _lastBackedSourcePath = currentPath;
                    });
                }
                catch
                {
                    // Silent per spec — a failed backup must never interrupt the user.
                }
                finally
                {
                    _ctx?.PostToUI(() => _busy = false);
                }
            });
        }

        // ---- helpers ----

        private static void EnsureDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        }

        private static string HashUtf8(string text)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(hash);
        }

        // Write temp, then replace target — crash-safe.
        private static void AtomicWrite(string targetPath, byte[] data)
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(dir)) throw new IOException("Invalid backup path.");

            string tmp = Path.Combine(dir, Path.GetFileName(targetPath) + ".tmp");
            File.WriteAllBytes(tmp, data);
            if (File.Exists(targetPath))
                File.Replace(tmp, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            else
                File.Move(tmp, targetPath);
        }

        // One rolling backup per document: <folder>/<basename>; Untitled -> Untitled.mwe; add .mwe if no ext.
        private static string BuildIntendedBackupPath(string? currentPath, string backupFolder)
        {
            string name = !string.IsNullOrWhiteSpace(currentPath)
                ? Path.GetFileName(currentPath)
                : "Untitled.mwe";
            if (string.IsNullOrWhiteSpace(Path.GetExtension(name)))
                name += ".mwe";
            return Path.Combine(backupFolder, name);
        }

        private static string NormalizePath(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static bool IsSamePath(string a, string b) =>
            string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase);

        private static bool IsUnderDirectory(string childPath, string parentDir)
        {
            string child = NormalizePath(childPath);
            string parent = NormalizePath(parentDir);
            if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) return true;
            return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }
}
