/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

using System.ComponentModel;

namespace MangoWriter
{
    public partial class MainForm
    {
        private void OnUndo(object sender, EventArgs e) => textBox.Undo();
        private void OnRedo(object sender, EventArgs e) => textBox.Redo();
        private void OnCut(object sender, EventArgs e) => textBox.Cut();
        private void OnCopy(object sender, EventArgs e) => textBox.Copy();
        private void OnPaste(object sender, EventArgs e) => textBox.Paste();
        private void OnDelete(object sender, EventArgs e)
        {
            int start = textBox.SelectionStart;
            int length = textBox.SelectionLength;
            if (length > 0)
            {
                textBox.SelectedText = "";
            }
            else if (start < textBox.TextLength)
            {
                textBox.Select(start, 1);
                textBox.SelectedText = "";
            }
        }
        private void OnSelectAll(object sender, EventArgs e) => textBox.SelectAll();

        private void OnTimeDate(object sender, EventArgs e)
        {
            int pos = textBox.SelectionStart;
            string timestamp = DateTime.Now.ToString();
            textBox.Text = textBox.Text.Insert(pos, timestamp);
            textBox.SelectionStart = pos + timestamp.Length;
        }

        private void OnGoTo(object sender, EventArgs e) => OnGoToLine();
        private void OnGoToLine()
        {
            string input = Microsoft.VisualBasic.Interaction.InputBox("Enter line number:", "Go To Line", "1");
            if (int.TryParse(input, out int lineNumber) && lineNumber > 0)
            {
                // Adjust for 0-based index
                int index = textBox.GetCharIndexFromLogicalLine(lineNumber - 1);
                if (index >= 0 && index < textBox.TextLength)
                {
                    textBox.SelectionStart = index;
                    textBox.SelectionLength = 0;
                    textBox.ScrollToCaret();
                }
                else
                {
                    MessageBox.Show("Line number is out of range.", "Go To Line", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        // Context menu items as fields (so they're accessible from event handlers)
        private ToolStripMenuItem undoContextItem;
        private ToolStripMenuItem cutContextItem;
        private ToolStripMenuItem copyContextItem;
        private ToolStripMenuItem pasteContextItem;
        private ToolStripMenuItem deleteContextItem;
        private ToolStripMenuItem redactContextItem;
        private ToolStripMenuItem selectAllContextItem;
        private void InitContextMenuStrip()
        {
            // Define named menu items with initial Enabled states
            undoContextItem = new ToolStripMenuItem("Undo", null, (s, e) => textBox.Undo())
            {
                Enabled = textBox.CanUndo
            };
            cutContextItem = new ToolStripMenuItem("Cut", null, (s, e) => textBox.Cut())
            {
                Enabled = textBox.SelectionLength > 0
            };
            copyContextItem = new ToolStripMenuItem("Copy", null, (s, e) => textBox.Copy())
            {
                Enabled = textBox.SelectionLength > 0
            };
            pasteContextItem = new ToolStripMenuItem("Paste", null, (s, e) => textBox.Paste())
            {
                Enabled = Clipboard.ContainsText() || Clipboard.ContainsData("MangoEncrypted")
            };
            deleteContextItem = new ToolStripMenuItem("Delete", null, (s, e) => textBox.SelectedText = "")
            {
                Enabled = textBox.SelectionLength > 0
            };
            // Hook the context menu item
            redactContextItem = new ToolStripMenuItem("Redact", null, RedactFromContext)
            {
                Enabled = textBox.SelectionLength > 0
            };
            selectAllContextItem = new ToolStripMenuItem("Select All", null, (s, e) => textBox.SelectAll())
            {
                Enabled = textBox.TextLength > 0
            };

            // Create context menu and add items
            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add(undoContextItem);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(cutContextItem);
            contextMenu.Items.Add(copyContextItem);
            contextMenu.Items.Add(pasteContextItem);
            contextMenu.Items.Add(deleteContextItem);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(redactContextItem);
            contextMenu.Items.Add(selectAllContextItem);

            // Hook dynamic enable/disable
            contextMenu.Opening += OnContextMenuOpening;

            // Assign
            textBox.ContextMenuStrip = contextMenu;
        }

        private void OnContextMenuOpening(object sender, CancelEventArgs e)
        {
            undoContextItem.Enabled = textBox.CanUndo;
            cutContextItem.Enabled = textBox.SelectionLength > 0;
            copyContextItem.Enabled = textBox.SelectionLength > 0;
            pasteContextItem.Enabled = Clipboard.ContainsText() || Clipboard.ContainsData("MangoEncrypted");
            deleteContextItem.Enabled = textBox.SelectionLength > 0;
            redactContextItem.Enabled = textBox.SelectionLength > 0;
            selectAllContextItem.Enabled = textBox.TextLength > 0;
        }

        // Defers the redact until after the context menu closes
        private void RedactFromContext(object sender, EventArgs e)
        {
            var item = sender as ToolStripItem;
            var cms = item?.GetCurrentParent() as ContextMenuStrip;
            var target = cms?.SourceControl as TextBoxBase ?? textBox; // fallback if needed

            // Defer to let the ContextMenuStrip close & focus return cleanly
            BeginInvoke(new Action(() =>
            {
                if (target == null || target.IsDisposed) return;
                if (!target.Focused) target.Focus();
                RedactInTextBox(target);
            }));
        }

    }
}