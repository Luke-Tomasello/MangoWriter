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

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace MangoWriter
{
    // Admin -> Automatic Backups. Reads current AutoBackup settings, writes them on OK, then lets
    // AutoBackup.SaveSettings restart the timer. Returns true when the user confirmed a change.
    public partial class AutoBackupDialog : Window
    {
        private bool _result;

        public AutoBackupDialog()
        {
            InitializeComponent();
            OkButton.Click += OnOk;
            CancelButton.Click += (_, _) => Close();
            BrowseButton.Click += OnBrowse;
            EnableCheck.IsCheckedChanged += (_, _) => SyncEnabledState();
        }

        public static async Task<bool> ShowAsync(Window owner)
        {
            var dlg = new AutoBackupDialog();
            dlg.EnableCheck.IsChecked = AutoBackup.ReadEnabled();
            dlg.MinutesBox.Value = AutoBackup.ReadFrequencyMinutes();
            dlg.FolderBox.Text = AutoBackup.ReadFolder();
            dlg.SyncEnabledState();
            await dlg.ShowDialog(owner);
            return dlg._result;
        }

        private void SyncEnabledState()
        {
            bool on = EnableCheck.IsChecked == true;
            MinutesBox.IsEnabled = on;
            FolderBox.IsEnabled = on;
            BrowseButton.IsEnabled = on;
        }

        private async void OnBrowse(object? sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Choose backup folder",
                AllowMultiple = false,
            });
            if (folders.Count > 0)
            {
                string? path = folders[0].TryGetLocalPath();
                if (!string.IsNullOrWhiteSpace(path)) FolderBox.Text = path;
            }
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            bool enabled = EnableCheck.IsChecked == true;
            int minutes = (int)(MinutesBox.Value ?? AutoBackup.DefaultMinutes);
            string folder = string.IsNullOrWhiteSpace(FolderBox.Text) ? AutoBackup.DefaultFolder : FolderBox.Text!;
            AutoBackup.SaveSettings(enabled, minutes, folder);
            _result = true;
            Close();
        }
    }
}
