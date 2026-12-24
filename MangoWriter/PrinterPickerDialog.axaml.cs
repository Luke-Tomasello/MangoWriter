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

using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace MangoWriter
{
    // A small, cross-platform-looking printer chooser used on Windows (where we drive PrintDocument).
    // It only knows a list of printer names + the default; the Windows-only enumeration lives in
    // WindowsPrinting and is passed in, so this dialog has no platform dependency itself.
    public partial class PrinterPickerDialog : Window
    {
        // The chosen printer + copies, or null if the user canceled.
        public sealed record Choice(string PrinterName, int Copies);

        private Choice? _choice;

        public PrinterPickerDialog()
        {
            InitializeComponent();
            PrintButton.Click += OnPrint;
            CancelButton.Click += (_, _) => Close();
        }

        public static async Task<Choice?> ShowAsync(Window owner, IReadOnlyList<string> printers, string? defaultPrinter)
        {
            var dlg = new PrinterPickerDialog();
            dlg.PrinterBox.ItemsSource = printers;
            if (printers.Count > 0)
            {
                int idx = 0;
                if (defaultPrinter is not null)
                    for (int i = 0; i < printers.Count; i++)
                        if (printers[i] == defaultPrinter) { idx = i; break; }
                dlg.PrinterBox.SelectedIndex = idx;
            }
            await dlg.ShowDialog(owner);
            return dlg._choice;
        }

        private void OnPrint(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (PrinterBox.SelectedItem is not string printer) return; // no printer to print to
            int copies = (int)(CopiesBox.Value ?? 1m);
            _choice = new Choice(printer, copies);
            Close();
        }
    }
}
