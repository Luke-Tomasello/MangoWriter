/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    using System;
    using System.Reflection;
    using System.Windows.Forms;

    public partial class MainForm
    {
        private void OnAbout(object sender, EventArgs e)
        {
            using var dialog = new Dialogs.About();
            dialog.ShowDialog(this);
        }

        private void OnWhatsNew(object sender, EventArgs e)
        {
            if (_isDirty)
            {
                var result = Dialogs.ConfirmSave(_filename);
                if (result == DialogResult.Yes)
                {
                    OnSave(sender, e);
                }
                else if (result == DialogResult.Cancel)
                {
                    return; // User chose to cancel
                }
            }

            BeginInvoke(LoadWhatsNew);
        }

        private void OnCommandline(object sender, EventArgs e)
        {
            var exe = System.IO.Path.GetFileName(Application.ExecutablePath);

            string message = $@"Usage:
{exe} <path-to-document> [-k <path-to-keyfile>]

Examples:
{exe} ""Documents\Private Notes.mwe""
{exe} ""Documents\Private Notes.mwe"" -k ""E:\Private Notes.mwk""

Notes:
- Enclose paths with spaces in quotes.
- The -k argument is optional.";

            Dialogs.ShieldDialog.Show(message, "Command-line Options");
        }

        public void LoadWhatsNew()
        {
            try
            {
                using Stream stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("MangoWriter.RtfDocs.WhatsNew.rtf");

                if (stream != null)
                {
                    // 🩰 Tap dance: Use a temporary RichTextBox to safely interpret RTF formatting.
                    // This extracts plain text with proper paragraph breaks and Unicode characters preserved,
                    // avoiding the flattening or formatting loss that occurs when pasting raw TXT into textBox.Text.
                    // This commonly happens in the tutorial when the user pastes text from, say, Notepad.
                    using var stagingBox = new RichTextBox();
                    stagingBox.LoadFile(stream, RichTextBoxStreamType.RichText);

                    // Now safely assign interpreted .Text with paragraph structure preserved
                    string reconstructed = string.Join(Environment.NewLine, stagingBox.Lines).Replace("\v", Environment.NewLine);
                    textBox.Text = reconstructed;

                    // establish the document
                    Application.DoEvents();  // Make sure OnTextBoxChanged has been processed
                    _filename = "WhatsNew";
                    MarkAsClean();
                }
                else
                {
                    textBox.Text = "Failed to load What's New.";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading What's New:\n" + ex.Message,
                    "What's New load Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        private void OnTutorial(object sender, EventArgs e)
        {
            if (_isDirty)
            {
                var result = Dialogs.ConfirmSave(_filename);
                if (result == DialogResult.Yes)
                {
                    OnSave(sender, e);
                }
                else if (result == DialogResult.Cancel)
                {
                    return; // User chose to cancel
                }
            }

            BeginInvoke(LoadTutorial);
        }

        public void LoadTutorial()
        {
            try
            {
                using Stream stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("MangoWriter.RtfDocs.Tutorial.rtf");

                if (stream != null)
                {
                    // 🩰 Tap dance: Use a temporary RichTextBox to safely interpret RTF formatting.
                    // This extracts plain text with proper paragraph breaks and Unicode characters preserved,
                    // avoiding the flattening or formatting loss that occurs when pasting raw TXT into textBox.Text.
                    // This commonly happens in the tutorial when the user pastes text from, say, Notepad.
                    using var stagingBox = new RichTextBox();
                    stagingBox.LoadFile(stream, RichTextBoxStreamType.RichText);

                    // Now safely assign interpreted .Text with paragraph structure preserved
                    string reconstructed = string.Join(Environment.NewLine, stagingBox.Lines).Replace("\v", Environment.NewLine);
                    textBox.Text = reconstructed;

                    // establish the document
                    Application.DoEvents();  // Make sure OnTextBoxChanged has been processed
                    _filename = "Tutorial";
                    MarkAsClean();
                }
                else
                {
                    textBox.Text = "Failed to load tutorial.";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading tutorial:\n" + ex.Message,
                    "Tutorial Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}