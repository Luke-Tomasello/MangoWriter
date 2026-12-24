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
    // Edit -> Go To. Asks for a 1-based line number; returns it, or null if canceled. The caller clamps
    // to the document and moves the caret.
    public partial class GoToDialog : Window
    {
        private int? _result;

        public GoToDialog()
        {
            InitializeComponent();
            OkButton.Click += OnOk;
            CancelButton.Click += (_, _) => Close();
        }

        public static async Task<int?> ShowAsync(Window owner, int currentLine, int lineCount)
        {
            var dlg = new GoToDialog();
            int max = Math.Max(1, lineCount);
            dlg.LineBox.Maximum = max;
            dlg.LineBox.Value = Math.Clamp(currentLine, 1, max);
            await dlg.ShowDialog(owner);
            return dlg._result;
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            _result = (int)(LineBox.Value ?? 1);
            Close();
        }
    }
}
