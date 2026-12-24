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
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MangoWriter
{
    // Security -> Auto-Lock. Asks for the idle timeout (1-120 min). Returns the chosen minutes, or
    // null if the user canceled (the caller reverts the menu check in that case).
    public partial class AutoLockDialog : Window
    {
        private int? _result;

        public AutoLockDialog()
        {
            InitializeComponent();
            OkButton.Click += OnOk;
            CancelButton.Click += (_, _) => Close();
        }

        public static async Task<int?> ShowAsync(Window owner, int currentMinutes)
        {
            var dlg = new AutoLockDialog();
            dlg.MinutesBox.Value = Math.Min(AutoLockService.MaxMinutes,
                Math.Max(AutoLockService.MinMinutes, currentMinutes));
            await dlg.ShowDialog(owner);
            return dlg._result;
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            _result = (int)(MinutesBox.Value ?? AutoLockService.DefaultMinutes);
            Close();
        }
    }
}
