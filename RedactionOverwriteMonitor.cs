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
    public class RedactionOverwriteMonitor
    {
        private readonly string? _id;
        private readonly RichTextBox _textbox;
        private bool _isTracking;
        public RedactionOverwriteMonitor(RichTextBox textbox, string? id)
        {
            _textbox = textbox ?? throw new ArgumentNullException(nameof(textbox));
            _id = id;
            _isTracking = false;
        }

        public bool HasRedactions()
        {
            return _textbox.Text.Contains('\u2588');
        }

        // Returns true only if `filename` matches `_id` (case-insensitive).
        public bool Overwrite(string filename)
        {
            if (string.IsNullOrEmpty(filename) || string.IsNullOrEmpty(_id))
                return false;

            return string.Equals(filename, _id, StringComparison.OrdinalIgnoreCase);
        }

        public void StartTracking()
        {
            _isTracking = true;
        }

        public void EndTracking()
        {
            _isTracking = false;
        }

        public bool CheckWarning()
        {
            return _isTracking && HasRedactions();
        }
    }
}

namespace MangoWriter
{
    public partial class MainForm
    {
        private RedactionOverwriteMonitor _redactionMonitor = new RedactionOverwriteMonitor(new RichTextBox(), null);
    }
}