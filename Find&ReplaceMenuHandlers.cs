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
        // 🌍 Track last search
        private string lastSearch = null;
        private int lastSearchIndex = -1;

        private Dialogs.FindDialog findDialog;
        private Dialogs.FindReplaceDialog activeReplaceDialog;

        private void OnFind(object sender, EventArgs e)
        {
            if (findDialog == null || findDialog.IsDisposed)
            {
                findDialog = new Dialogs.FindDialog(this.textBox);
                lastSearch = findDialog.FindText; // Initialize lastSearch
                lastSearchIndex = textBox.SelectionStart;
                findDialog.Show(this); // Show it modelessly
            }
            else if (!findDialog.Visible)
            {
                lastSearch = findDialog.FindText; // Update lastSearch
                lastSearchIndex = textBox.SelectionStart;
                findDialog.Show(this); // Re-show if hidden
            }

            findDialog.BringToFront(); // Always raise it
        }

        private void OnReplace(object sender, EventArgs e)
        {
            if (activeReplaceDialog == null || activeReplaceDialog.IsDisposed)
            {
                activeReplaceDialog = new Dialogs.FindReplaceDialog(this.textBox);
                lastSearch = activeReplaceDialog.FindText; // Initialize lastSearch
                lastSearchIndex = textBox.SelectionStart;
                activeReplaceDialog.Show(this); // Show modelessly
            }
            else if (!activeReplaceDialog.Visible)
            {
                lastSearch = activeReplaceDialog.FindText; // Update lastSearch
                lastSearchIndex = textBox.SelectionStart;
                activeReplaceDialog.Show(this); // Re-show if hidden
            }

            activeReplaceDialog.BringToFront(); // Always raise it
        }

        public void OnFindNext(object sender, EventArgs e)
        {
            if (activeReplaceDialog != null && activeReplaceDialog.Visible && !string.IsNullOrEmpty(activeReplaceDialog.FindText))
            {
                lastSearch = activeReplaceDialog.FindText;
                lastSearchIndex = textBox.SelectionStart;
                bool searchUp = activeReplaceDialog.radioUp.Checked;
                FindFromCaret(searchUp);
            }
            else if (findDialog != null && findDialog.Visible && !string.IsNullOrEmpty(findDialog.FindText))
            {
                lastSearch = findDialog.FindText;
                lastSearchIndex = textBox.SelectionStart;
                bool searchUp = findDialog.radioUp.Checked;
                FindFromCaret(searchUp);
            }
            else if (!string.IsNullOrEmpty(lastSearch))
            {
                bool searchUp = false; // Default to down if no dialog
                if (findDialog != null && findDialog.Visible)
                    searchUp = findDialog.radioUp.Checked;
                else if (activeReplaceDialog != null && activeReplaceDialog.Visible)
                    searchUp = activeReplaceDialog.radioUp.Checked;
                FindFromCaret(searchUp);
            }
            else
            {
                OnFind(sender, e); // No prior search
            }
        }

        public void OnFindPrevious(object sender, EventArgs e)
        {
            if (activeReplaceDialog != null && activeReplaceDialog.Visible && !string.IsNullOrEmpty(activeReplaceDialog.FindText))
            {
                lastSearch = activeReplaceDialog.FindText;
                lastSearchIndex = textBox.SelectionStart;
                bool searchUp = !activeReplaceDialog.radioUp.Checked; // Opposite of dialog direction
                FindFromCaret(searchUp);
            }
            else if (findDialog != null && findDialog.Visible && !string.IsNullOrEmpty(findDialog.FindText))
            {
                lastSearch = findDialog.FindText;
                lastSearchIndex = textBox.SelectionStart;
                bool searchUp = !findDialog.radioUp.Checked; // Opposite of dialog direction
                FindFromCaret(searchUp);
            }
            else if (!string.IsNullOrEmpty(lastSearch))
            {
                bool searchUp = true; // Default to up if no dialog
                if (findDialog != null && findDialog.Visible)
                    searchUp = !findDialog.radioUp.Checked;
                else if (activeReplaceDialog != null && activeReplaceDialog.Visible)
                    searchUp = !activeReplaceDialog.radioUp.Checked;
                FindFromCaret(searchUp);
            }
            else
            {
                OnFind(sender, e);
            }
        }

        // 🔍 Core find logic (up or down)
        private void FindFromCaret(bool searchUp)
        {
            int start = textBox.SelectionStart + (searchUp ? 0 : textBox.SelectionLength);
            StringComparison comparison = (findDialog != null && findDialog.Visible && findDialog.chkMatchCase.Checked)
                ? StringComparison.CurrentCulture
                : (activeReplaceDialog != null && activeReplaceDialog.Visible && activeReplaceDialog.chkMatchCase.Checked)
                    ? StringComparison.CurrentCulture
                    : StringComparison.OrdinalIgnoreCase;
            bool wholeWord = (findDialog != null && findDialog.Visible && findDialog.chkWholeWord.Checked) ||
                             (activeReplaceDialog != null && activeReplaceDialog.Visible && activeReplaceDialog.chkWholeWord.Checked);

            int found;
            if (searchUp)
            {
                int limit = textBox.SelectionStart;
                found = textBox.Text.LastIndexOf(lastSearch, limit - 1, limit, comparison);
                while (found != -1 && wholeWord && !IsWholeWordMatch(textBox.Text, found, lastSearch.Length))
                {
                    found = textBox.Text.LastIndexOf(lastSearch, found - 1, found, comparison);
                }
            }
            else
            {
                found = textBox.Text.IndexOf(lastSearch, start, comparison);
                while (found != -1 && wholeWord && !IsWholeWordMatch(textBox.Text, found, lastSearch.Length))
                {
                    found = textBox.Text.IndexOf(lastSearch, found + 1, comparison);
                }
            }

            if (found >= 0)
            {
                textBox.Select(found, lastSearch.Length);
                textBox.ScrollToCaret();
                lastSearchIndex = found;
            }
            else
            {
                MessageBox.Show("No further occurrence found.", "Find", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        // 🔍 Helper for whole word matching
        private bool IsWholeWordMatch(string text, int index, int length)
        {
            bool leftOK = (index == 0) || !char.IsLetterOrDigit(text[index - 1]);
            bool rightOK = (index + length == text.Length) || !char.IsLetterOrDigit(text[index + length]);
            return leftOK && rightOK;
        }
    }
}
