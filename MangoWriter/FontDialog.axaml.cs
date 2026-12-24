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
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace MangoWriter
{
    // Format -> Font. A cross-platform font picker (family list + size + live preview) standing in for
    // the Windows-only WinForms FontDialog. Returns the chosen family and size, or null if canceled.
    public partial class FontDialog : Window
    {
        public readonly record struct FontChoice(FontFamily Family, double Size);

        private FontChoice? _result;

        public FontDialog()
        {
            InitializeComponent();
            OkButton.Click += OnOk;
            CancelButton.Click += (_, _) => Close();
            FamilyList.SelectionChanged += (_, _) => UpdatePreview();
            SizeBox.ValueChanged += (_, _) => UpdatePreview();
        }

        public static async Task<FontChoice?> ShowAsync(Window owner, FontFamily current, double currentSize)
        {
            var dlg = new FontDialog();

            var names = FontManager.Current.SystemFonts
                .Select(f => f.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            dlg.FamilyList.ItemsSource = names;

            string? currentName = current?.Name;
            dlg.FamilyList.SelectedItem =
                names.FirstOrDefault(n => string.Equals(n, currentName, StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault();
            dlg.FamilyList.ScrollIntoView(dlg.FamilyList.SelectedItem);

            dlg.SizeBox.Value = (decimal)Math.Clamp(currentSize, 8, 48);
            dlg.UpdatePreview();

            await dlg.ShowDialog(owner);
            return dlg._result;
        }

        private void UpdatePreview()
        {
            if (FamilyList?.SelectedItem is string name && !string.IsNullOrEmpty(name))
                Preview.FontFamily = new FontFamily(name);
            if (SizeBox is not null)
                Preview.FontSize = (double)(SizeBox.Value ?? 14);
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (FamilyList.SelectedItem is string name && !string.IsNullOrEmpty(name))
                _result = new FontChoice(new FontFamily(name), (double)(SizeBox.Value ?? 14));
            Close();
        }
    }
}
