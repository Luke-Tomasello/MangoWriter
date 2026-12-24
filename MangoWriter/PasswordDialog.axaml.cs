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

namespace MangoWriter
{
    // Prompts for a document password. In confirm mode (sealing a new .mwe) it shows a second box and
    // refuses to return until the two match; in plain mode (opening a .mwe) it asks once. Returns the
    // entered password, or null if the user cancelled.
    public partial class PasswordDialog : Window
    {
        private string? _result;
        private bool _requireConfirm;

        public PasswordDialog()
        {
            InitializeComponent();

            ShowCheck.IsCheckedChanged += (_, _) =>
            {
                bool reveal = ShowCheck.IsChecked == true;
                PasswordBox.RevealPassword = reveal;
                ConfirmBox.RevealPassword = reveal;
            };
            OkButton.Click += (_, _) => Submit();
            CancelButton.Click += (_, _) => Close();
            Opened += (_, _) => PasswordBox.Focus();
        }

        public static async Task<string?> ShowAsync(
            Window owner, string title, string prompt, bool requireConfirm)
        {
            var dialog = new PasswordDialog { Title = title, _requireConfirm = requireConfirm };
            dialog.PromptText.Text = prompt;
            dialog.ConfirmBox.IsVisible = requireConfirm;

            await dialog.ShowDialog(owner);
            return dialog._result;
        }

        private void Submit()
        {
            string password = PasswordBox.Text ?? string.Empty;

            if (password.Length == 0)
            {
                ShowError("Please enter a password.");
                return;
            }

            if (_requireConfirm && password != (ConfirmBox.Text ?? string.Empty))
            {
                ShowError("The passwords do not match.");
                return;
            }

            _result = password;
            Close();
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.IsVisible = true;
        }
    }
}
