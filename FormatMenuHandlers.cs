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

namespace MangoWriter
{
    public partial class MainForm
    {
        private void OnWordWrap(object sender, EventArgs e)
        {
            // Do NOT toggle RichTextBox.WordWrap at runtime—reflow can nuke undo and break the context menu.
            // Use our EM_SETTARGETDEVICE-based helper to switch wrapping safely.
            textBox.EnableWrap(wordWrapMenuItem.Checked);

            // make sure wrapping is complete before we calc lines/cols
            BeginInvoke((Action)UpdateCaretPositionIfChanged);
        }

        private void OnFont(object sender, EventArgs e)
        {
            using var fontDialog = new FontDialog();
            fontDialog.Font = textBox.Font;

            if (fontDialog.ShowDialog() == DialogResult.OK)
            {
                textBox.Font = fontDialog.Font;
                FontHelper.SaveFontToConfig("DefaultFont", fontDialog.Font);
            }
        }

    }
}
