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

namespace MangoWriter
{
    // Page Setup (File -> Page Setup). Edits the margins + header/footer that drive the shared
    // PageLayout used by PDF export and, later, Print. Values persist in UiSettings so the choice
    // sticks across sessions. Ported from MWS PageSetupDialog; the header/footer tag grammar
    // (&d &t &f &p; &l &c &r) is expanded by DocumentPaginator at render time. Returns true on OK.
    public partial class PageSetupDialog : Window
    {
        private bool _result;

        public PageSetupDialog()
        {
            InitializeComponent();
            OkButton.Click += OnOk;
            CancelButton.Click += (_, _) => Close();
        }

        public static async Task<bool> ShowAsync(Window owner)
        {
            var dlg = new PageSetupDialog();
            dlg.LeftBox.Value = (decimal)UiSettings.PageMarginLeftInches;
            dlg.RightBox.Value = (decimal)UiSettings.PageMarginRightInches;
            dlg.TopBox.Value = (decimal)UiSettings.PageMarginTopInches;
            dlg.BottomBox.Value = (decimal)UiSettings.PageMarginBottomInches;
            dlg.HeaderBox.Text = UiSettings.PageHeader;
            dlg.FooterBox.Text = UiSettings.PageFooter;
            await dlg.ShowDialog(owner);
            return dlg._result;
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            UiSettings.PageMarginLeftInches = (double)(LeftBox.Value ?? 1.0m);
            UiSettings.PageMarginRightInches = (double)(RightBox.Value ?? 1.0m);
            UiSettings.PageMarginTopInches = (double)(TopBox.Value ?? 1.0m);
            UiSettings.PageMarginBottomInches = (double)(BottomBox.Value ?? 1.0m);
            UiSettings.PageHeader = HeaderBox.Text ?? string.Empty;
            UiSettings.PageFooter = FooterBox.Text ?? string.Empty;
            _result = true;
            Close();
        }
    }
}
