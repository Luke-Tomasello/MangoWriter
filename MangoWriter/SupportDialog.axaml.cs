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

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MangoWriter
{
    // "Support MangoWriter…" dialog, as MangoSeal has it: a short note plus tip/sponsor links. The
    // HyperlinkButtons open the user's default browser (a user-initiated action — not telemetry, so it
    // does not break MangoWriter's air-gapped promise). Each link's destination URL is shown as a tooltip
    // (Avalonia renders tooltips itself, so they work the same on Windows, Linux, and macOS).
    public partial class SupportDialog : Window
    {
        public SupportDialog()
        {
            InitializeComponent();
        }

        private void OnClose(object? sender, RoutedEventArgs e) => Close();
    }
}
