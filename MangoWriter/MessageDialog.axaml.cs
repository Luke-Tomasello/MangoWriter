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
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace MangoWriter
{
    // A minimal modal dialog: a message, an optional icon, and one or more buttons. Returns the clicked
    // button's text (or an empty string if the window was closed without a choice). Used for save
    // prompts, About, and the standardized shield error/security dialog (ShowShieldAsync).
    public partial class MessageDialog : Window
    {
        private string _result = string.Empty;

        // Standardized shield glyph for error / security dialogs (ported from MWS shield-warning.ico).
        private static readonly Bitmap? Shield = LoadAsset("shield-warning.png");

        private static Bitmap? LoadAsset(string name)
        {
            try { return new Bitmap(AssetLoader.Open(new Uri($"avares://MangoWriter/Assets/{name}"))); }
            catch { return null; }
        }

        public MessageDialog()
        {
            InitializeComponent();
        }

        // Plain message dialog (no icon): save prompts, About, informational notices.
        public static Task<string> ShowAsync(Window owner, string title, string message, params string[] buttons) =>
            ShowCoreAsync(owner, title, message, null, buttons);

        // Standardized error / security dialog with the shield icon (mirrors MWS ShieldDialog). Defaults
        // to a single OK button when none are given.
        public static Task<string> ShowShieldAsync(Window owner, string title, string message, params string[] buttons) =>
            ShowCoreAsync(owner, title, message, Shield, buttons.Length == 0 ? new[] { "OK" } : buttons);

        private static async Task<string> ShowCoreAsync(
            Window owner, string title, string message, Bitmap? icon, string[] buttons)
        {
            var dialog = new MessageDialog { Title = title };
            dialog.MessageText.Text = message;

            if (icon != null)
            {
                dialog.IconImage.Source = icon;
                dialog.IconImage.IsVisible = true;
            }

            foreach (string label in buttons)
            {
                string captured = label;
                var button = new Button
                {
                    Content = captured,
                    MinWidth = 92,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                };
                button.Click += (_, _) =>
                {
                    dialog._result = captured;
                    dialog.Close();
                };
                dialog.ButtonBar.Children.Add(button);
            }

            await dialog.ShowDialog(owner);
            return dialog._result;
        }
    }
}
