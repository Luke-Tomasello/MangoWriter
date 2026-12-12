/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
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
