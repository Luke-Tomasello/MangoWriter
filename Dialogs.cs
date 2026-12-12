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

using System.Reflection;
using System.Text;

namespace MangoWriter
{
    public enum SelectRtf
    {
        RegEx_Generic,
        RegEx_Redaction,
        RegEx_Surname
    }
    public enum ReplaceMode
    {
        Replace,
        Redact
    }
    public static partial class Dialogs
    {

        public sealed class RegexHelpDialog : Form
        {
            private readonly RichTextBox _rtb = new()
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                DetectUrls = false,
                BorderStyle = BorderStyle.None,
                HideSelection = false,
                ShortcutsEnabled = true,
                ScrollBars = RichTextBoxScrollBars.Both
            };
            public RegexHelpDialog(SelectRtf which)
            {
                Text = "Regular Expression Help";
                StartPosition = FormStartPosition.CenterParent;
                MinimizeBox = MaximizeBox = false;
                ShowInTaskbar = false;
                Width = 720; Height = 520; KeyPreview = true;
                // Set titlebar icon
                var asm = Assembly.GetExecutingAssembly();
                using Stream iconStream = asm.GetManifestResourceStream("MangoWriter.favicon.ico");
                if (iconStream != null)
                {
                    Icon = new Icon(iconStream);
                }
                // Add context menu with Copy option
                var contextMenu = new ContextMenuStrip();
                var copyItem = new ToolStripMenuItem("Copy");
                copyItem.Click += (_, __) =>
                {
                    if (_rtb.SelectedText.Length > 0)
                        _rtb.Copy(); // Copy selected text to clipboard
                };
                contextMenu.Items.Add(copyItem);
                _rtb.ContextMenuStrip = contextMenu;
                Controls.Add(_rtb);
                LoadRtf(which);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Escape)
                {
                    Close();
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            private void LoadRtf(SelectRtf which)
            {
                // Map the enum to your resource file name
                string logicalName = which switch
                {
                    SelectRtf.RegEx_Generic => "MangoWriter.RtfDocs.RegEx_Generic.rtf",
                    SelectRtf.RegEx_Redaction => "MangoWriter.RtfDocs.RegEx_Redaction.rtf",
                    SelectRtf.RegEx_Surname => "MangoWriter.RtfDocs.RegEx_Surnames.rtf",
                    _ => "MangoWriter.RtfDocs.RegEx_Generic.rtf"
                };

                var asm = Assembly.GetExecutingAssembly();

                // Be flexible: locate by suffix to tolerate namespace/assembly renames
                string resourceName =
                    asm.GetManifestResourceNames()
                       .FirstOrDefault(n => n.EndsWith(logicalName, StringComparison.OrdinalIgnoreCase))
                    ?? logicalName;

                using Stream s = asm.GetManifestResourceStream(resourceName)
                    ?? throw new InvalidOperationException($"Embedded resource not found: {logicalName}");

                using var sr = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                string rtf = sr.ReadToEnd();

                // Load as RTF (fallback to plain text if somehow not RTF)
                if (rtf.StartsWith(@"{\rtf", StringComparison.Ordinal))
                    _rtb.Rtf = rtf;
                else
                    _rtb.Text = rtf;
            }
        }

        public sealed class AutoLockDialog : Form
        {
            private NumericUpDown _num;
            private Button _ok, _cancel;
            public int TimeoutMinutes => (int)_num.Value;

            public AutoLockDialog(int initialMinutes = 10)
            {
                Text = "Auto-Lock Timeout";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = MinimizeBox = false;
                ClientSize = new Size(320, 130);

                var lbl = new Label
                {
                    AutoSize = false,
                    Left = 12,
                    Top = 12,
                    Width = 296,
                    Height = 40,
                    Text = "Lock and mask screen after this many minutes of inactivity:",
                };

                _num = new NumericUpDown
                {
                    Left = 12,
                    Top = 58,
                    Width = 80,
                    Minimum = 1,
                    Maximum = 120,
                    Increment = 1,
                    Value = Math.Max(1, Math.Min(120, initialMinutes))
                };

                _ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 146, Top = 86, Width = 75 };
                _cancel = new Button
                { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 233, Top = 86, Width = 75 };

                AcceptButton = _ok;
                CancelButton = _cancel;

                Controls.AddRange(new Control[] { lbl, _num, _ok, _cancel });
            }
        }

        public class PageSetupDialog : Form
        {
            public float MarginLeft
            {
                get => (float)numLeft.Value;
                set => numLeft.Value = (decimal)value;
            }

            public float MarginRight
            {
                get => (float)numRight.Value;
                set => numRight.Value = (decimal)value;
            }

            public float MarginTop
            {
                get => (float)numTop.Value;
                set => numTop.Value = (decimal)value;
            }

            public float MarginBottom
            {
                get => (float)numBottom.Value;
                set => numBottom.Value = (decimal)value;
            }

            public string Header
            {
                get => txtHeader.Text;
                set => txtHeader.Text = value;
            }

            public string Footer
            {
                get => txtFooter.Text;
                set => txtFooter.Text = value;
            }

            private NumericUpDown numLeft, numRight, numTop, numBottom;
            private TextBox txtHeader, txtFooter;
            private Button btnOK, btnCancel;
            private readonly StickyNote stickyNote = new StickyNote();

            public PageSetupDialog()
            {
                Text = "Page Setup";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                ClientSize = new Size(420, 240);
                StartPosition = FormStartPosition.CenterParent;

                var groupMargins = new GroupBox
                { Text = "Margins (inches)", Location = new Point(10, 10), Size = new Size(240, 120) };
                Label lblLeft = new Label { Text = "Left:", Location = new Point(10, 25), AutoSize = true };
                Label lblRight = new Label { Text = "Right:", Location = new Point(10, 55), AutoSize = true };
                Label lblTop = new Label { Text = "Top:", Location = new Point(125, 25), AutoSize = true };
                Label lblBottom = new Label { Text = "Bottom:", Location = new Point(125, 55), AutoSize = true };

                numLeft = CreateMarginBox(55, 22, 0.75m);
                numRight = CreateMarginBox(55, 52, 0.75m);
                numTop = CreateMarginBox(170, 22, 1.00m);
                numBottom = CreateMarginBox(170, 52, 1.00m);

                groupMargins.Controls.AddRange(new Control[]
                    { lblLeft, lblRight, lblTop, lblBottom, numLeft, numRight, numTop, numBottom });
                Controls.Add(groupMargins);

                Label lblHeader = new Label { Text = "Header:", Location = new Point(10, 150), AutoSize = true };
                txtHeader = new TextBox { Location = new Point(70, 148), Width = 300 };
                Label lblHeaderHelp = new Label
                {
                    Text = "?",
                    Location = new Point(375, 150),
                    AutoSize = true,
                    Font = new Font(Font.FontFamily, Font.Size, FontStyle.Underline)
                };

                Label lblFooter = new Label { Text = "Footer:", Location = new Point(10, 180), AutoSize = true };
                txtFooter = new TextBox { Location = new Point(70, 178), Width = 300 };
                Label lblFooterHelp = new Label
                {
                    Text = "?",
                    Location = new Point(375, 180),
                    AutoSize = true,
                    Font = new Font(Font.FontFamily, Font.Size, FontStyle.Underline)
                };

                string tooltipText = "Header/Footer macros:\n" +
                                     "• &&l - Left-align text\n" +
                                     "• &&c - Center-align text\n" +
                                     "• &&r - Right-align text\n" +
                                     "• &&d - Current date\n" +
                                     "• &&t - Current time\n" +
                                     "• &&f - Document filename\n" +
                                     "• &&p - Page number";
                stickyNote.SetTooltip(lblHeaderHelp, tooltipText);
                stickyNote.SetTooltip(lblFooterHelp, tooltipText);

                Controls.AddRange(new Control[]
                    { lblHeader, txtHeader, lblHeaderHelp, lblFooter, txtFooter, lblFooterHelp });

                btnOK = new Button
                {
                    Text = "OK",
                    DialogResult = DialogResult.OK,
                    Location = new Point(230, 210),
                    Size = new Size(80, 26)
                };
                btnCancel = new Button
                {
                    Text = "Cancel",
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(310, 210),
                    Size = new Size(80, 26)
                };
                Controls.AddRange(new Control[] { btnOK, btnCancel });

                AcceptButton = btnOK;
                CancelButton = btnCancel;
            }

            private NumericUpDown CreateMarginBox(int x, int y, decimal defaultValue)
            {
                return new NumericUpDown
                {
                    Location = new Point(x, y),
                    Width = 55,
                    DecimalPlaces = 2,
                    Increment = 0.25m,
                    Minimum = 0.25m,
                    Maximum = 5.00m,
                    Value = defaultValue
                };
            }
        }

        public class StickyNote
        {
            private readonly ToolTip _tooltip;

            public StickyNote()
            {
                _tooltip = new ToolTip
                {
                    OwnerDraw = true,
                    AutoPopDelay = 10000,
                    InitialDelay = 500,
                    ReshowDelay = 500
                };
                _tooltip.Draw += OnTooltipDraw;
                _tooltip.Popup += OnTooltipPopup;
            }

            private void OnTooltipDraw(object sender, DrawToolTipEventArgs e)
            {
                e.Graphics.FillRectangle(Brushes.LightYellow, e.Bounds);
                e.Graphics.DrawRectangle(Pens.Black, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);

                TextRenderer.DrawText(
                    e.Graphics,
                    e.ToolTipText,
                    SystemFonts.DefaultFont,
                    e.Bounds,
                    Color.Black,
                    TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top |
                    TextFormatFlags.VerticalCenter);
            }

            private void OnTooltipPopup(object sender, PopupEventArgs e)
            {
                var toolTip = sender as ToolTip;
                if (toolTip == null) return;

                string tooltipText = toolTip.GetToolTip(e.AssociatedControl);

                Size proposedSize = new Size(300, 200); // Max size
                Size newSize = TextRenderer.MeasureText(
                    tooltipText,
                    SystemFonts.DefaultFont,
                    proposedSize,
                    TextFormatFlags.WordBreak);

                e.ToolTipSize = newSize;
            }

            public void SetTooltip(Control control, string text)
            {
                _tooltip.SetToolTip(control, text);
            }

            public void SetTooltip(ToolStripItem item, string text)
            {
                // The trick is to use the ToolStripItem's owner control for the tooltip.
                // When the ToolStripItem is part of a StatusStrip, its Owner is the StatusStrip, which is a Control.
                _tooltip.SetToolTip(item.Owner, text);
                // This is the correct approach and will produce a single drawing surface.
            }
        }

        public class PasswordPromptForm : Form
        {
            private Label promptLabel;
            private Label guidanceLabel;
            private Label strengthLabel;
            private TextBox passwordBox;
            private CheckBox showPasswordCheckbox;
            private Button okButton;
            private Button cancelButton;

            public string Password => passwordBox.Text;
            public bool Canceled { get; private set; } = true;

            /// <summary>
            /// Modal dialog to securely prompt the user for a password.
            /// Includes strength feedback, visibility toggle, and validation.
            /// This dialog is used in critical security contexts, so behavior and layout
            /// should not be modified casually.
            /// </summary>
            public PasswordPromptForm(string prompt = "Enter Password")
            {
                // ================================
                // Window configuration
                // ================================
#if DEBUG
                Text = "Password Required (Dev Override)"; // Debug title for clarity in dev builds
#else
                Text = "Password Required"; // Standard title for release builds
#endif
                Width = 350;
                Height = 220;
                FormBorderStyle = FormBorderStyle.FixedDialog; // Prevent resizing
                StartPosition = FormStartPosition.CenterParent; // Center relative to parent
                MaximizeBox = false;
                MinimizeBox = false;
                Font = SystemFonts.MessageBoxFont;

                // ================================
                // Prompt label (top line of text)
                // ================================
                promptLabel = new Label
                {
                    Text = prompt,
                    Dock = DockStyle.Top,
                    Height = 24,
                    TextAlign = ContentAlignment.MiddleCenter
                };

                // ================================
                // Guidance label (best practices hint)
                // ================================
                guidanceLabel = new Label
                {
                    Text = "Use a mix of upper/lowercase, symbols, numbers, or spaces.",
                    Dock = DockStyle.Top,
                    Height = 36,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = SystemColors.GrayText
                };

                // ================================
                // Strength label (dynamic password strength feedback)
                // ================================
                strengthLabel = new Label
                {
                    Text = "Strength: ",
                    Dock = DockStyle.Top,
                    Height = 20,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Color.DarkRed
                };

                // ================================
                // Password entry box
                // NOTE:
                //  - Margin on a docked control does NOT create insets on the Form.
                //  - To get left/right spacing while keeping DockStyle.Top stacking,
                //    we wrap the TextBox in a Panel and use the Panel's Padding.
                // ================================
                passwordBox = new TextBox
                {
                    PasswordChar = '•',
                    Dock = DockStyle.Fill // Fill the padded interior of the panel
                };
                passwordBox.TextChanged += (_, _) => EvaluateStrength(); // Update strength as user types
                // (Optional UX: also enable/disable OK here if you like)
                // passwordBox.TextChanged += (_, _) => okButton.Enabled = !string.IsNullOrWhiteSpace(passwordBox.Text);

                // Container panel providing horizontal padding (visual margins)
                var passwordPanel = new Panel
                {
                    Dock = DockStyle.Top,
                    Padding = new Padding(20, 5, 20, 5), // ← left/right insets
                    Height = passwordBox.PreferredHeight + 10 // textbox height + vertical padding
                };
                passwordPanel.Controls.Add(passwordBox);

                // ================================
                // "Show password" checkbox
                // ================================
                showPasswordCheckbox = new CheckBox
                {
                    Text = "Show password",
                    TextAlign = ContentAlignment.MiddleLeft,
                    AutoSize = true,
                    Dock = DockStyle.Top,
                    Padding = new Padding(15, 0, 0, 5) // Indent from left
                };
                showPasswordCheckbox.CheckedChanged += (s, e) =>
                {
                    passwordBox.PasswordChar = showPasswordCheckbox.Checked ? '\0' : '•';
                };

                // ================================
                // OK button
                // - Enabled only when password field is non-empty
                // ================================
                okButton = new Button
                {
                    Text = "OK",
                    Dock = DockStyle.Left,
                    Width = 100,
                    Enabled = false
                };

                // ================================
                // Cancel button
                // ================================
                cancelButton = new Button
                {
                    Text = "Cancel",
                    DialogResult = DialogResult.Cancel,
                    Dock = DockStyle.Right,
                    Width = 100
                };

                // ================================
                // Button panel (holds OK & Cancel)
                // ================================
                var buttonPanel = new Panel
                {
                    Dock = DockStyle.Bottom,
                    Height = 40
                };
                buttonPanel.Controls.Add(okButton);
                buttonPanel.Controls.Add(cancelButton);

                // ================================
                // Dialog button assignments
                // ================================
                AcceptButton = okButton;
                CancelButton = cancelButton;

                // ================================
                // Add controls to form (top-to-bottom order)
                // ================================
                Controls.Add(passwordPanel); // ← padded container with the textbox
                Controls.Add(showPasswordCheckbox);
                Controls.Add(strengthLabel);
                Controls.Add(guidanceLabel);
                Controls.Add(promptLabel);
                Controls.Add(buttonPanel);

                // ================================
                // Event handlers
                // ================================
                okButton.Click += (s, e) =>
                {
                    if (string.IsNullOrWhiteSpace(passwordBox.Text))
                    {
                        MessageBox.Show(
                            "Please enter a password or click Cancel.",
                            "Missing Password",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        passwordBox.Focus();
                        return;
                    }

                    Canceled = false;
                    DialogResult = DialogResult.OK;
                    Close();
                };

                cancelButton.Click += (s, e) =>
                {
                    Canceled = true;
                    DialogResult = DialogResult.Cancel;
                    Close();
                };
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                passwordBox.Focus();
            }

            private void EvaluateStrength()
            {
                string pwd = passwordBox.Text;
                int score = GetEntropyScore(pwd);
                string label;
                Color color;

                if (score >= 60)
                {
                    label = "Strong";
                    color = Color.Green;
                }
                else if (score >= 45)
                {
                    label = "Okay";
                    color = Color.DarkOrange;
                }
                else
                {
                    label = "Weak";
                    color = Color.DarkRed;
                }

                strengthLabel.Text = $"Strength: {label}";
                strengthLabel.ForeColor = color;

#if DEBUG
                okButton.Enabled = !string.IsNullOrWhiteSpace(pwd);
#else
                okButton.Enabled = score >= 45;
#endif
            }

            private int GetEntropyScore(string password)
            {
                if (string.IsNullOrEmpty(password)) return 0;

                int pool = 0;
                if (password.Any(char.IsLower)) pool += 26;
                if (password.Any(char.IsUpper)) pool += 26;
                if (password.Any(char.IsDigit)) pool += 10;
                if (password.Any(c => "!@#$%^&*()_+-=[]{}|;:'\",.<>?/\\`~".Contains(c))) pool += 32;
                if (password.Any(char.IsWhiteSpace)) pool += 1;
                if (password.Any(c => c > 127)) pool += 50; // emoji or extended Unicode

                return (int)(Math.Log(pool, 2) * password.Length);
            }
        }

        public static DialogResult ConfirmSave(string filename)
        {
            string shortName = string.IsNullOrEmpty(filename) ? "Untitled" : Path.GetFileName(filename);
            string message = $"Do you want to save changes to {shortName}?";

            return MessageBox.Show(
                message,
                "MangoWriter",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1
            );
        }
        public static class RedactionOverwriteDialog
        {
            public static RedactionSaveChoice Show()
            {
                var message = BuildMessage();

                // Make the safe path (Save As…) the default Accept button:
                // OK   => Save As…
                // Yes  => Save & Overwrite
                // Cancel => Cancel
                var dr = ShieldDialogQuery.Show(
                    message,
                    "Redaction Overwrite Warning",
                    null, null,
                    ("Save As…", System.Windows.Forms.DialogResult.OK),
                    ("Save && Overwrite", System.Windows.Forms.DialogResult.Yes),
                    ("Cancel", System.Windows.Forms.DialogResult.Cancel)
                );

                return dr switch
                {
                    System.Windows.Forms.DialogResult.OK => RedactionSaveChoice.SaveAs,
                    System.Windows.Forms.DialogResult.Yes => RedactionSaveChoice.Overwrite,
                    _ => RedactionSaveChoice.Cancel
                };
            }

            private static string BuildMessage()
            {
                var sb = new StringBuilder(512);

                sb.AppendLine("Saving now will permanently remove redacted data from the original document.");
                sb.AppendLine();
                sb.AppendLine("It is highly recommend you choose \"Save As...\" to save a new redacted copy and preserve the original file.");
                sb.AppendLine();
                sb.AppendLine("To overwrite the original, select \"Save && Overwrite.\"");

                return sb.ToString();
            }
        }
        public static class RedactionUnSavedDialog
        {
            public static RedactionSaveChoice Show()
            {
                var message = BuildMessage();
                // Make "Save" the default Accept button:
                // OK => Save
                // Cancel => Cancel
                var dr = ShieldDialogQuery.Show(
                    message,
                    "Redaction Unsaved Warning",
                    null, null,
                    ("Save", System.Windows.Forms.DialogResult.OK),
                    ("Cancel", System.Windows.Forms.DialogResult.Cancel)
                );
                return dr switch
                {
                    System.Windows.Forms.DialogResult.OK => RedactionSaveChoice.Save,
                    _ => RedactionSaveChoice.Cancel
                };
            }

            private static string BuildMessage()
            {
                var sb = new StringBuilder(512);
                sb.AppendLine("You are saving a new document with redactions for the first time.");
                sb.AppendLine("This will create a redacted version without preserving an unredacted original.");
                sb.AppendLine();
                sb.AppendLine("Select 'Save' to proceed, or 'Cancel' to avoid saving the redacted content.");
                return sb.ToString();
            }
        }
        public class About : Form
        {
            public About()
            {
                Text = "About MangoWriter"; // (use the brand: no space)
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                ClientSize = new Size(450, 260);
                Font = SystemFonts.MessageBoxFont;

                var asm = Assembly.GetExecutingAssembly();
                using Stream iconStream = asm.GetManifestResourceStream("MangoWriter.favicon.ico");
                Icon icon = new Icon(iconStream, new Size(32, 32));

                var picture = new PictureBox
                {
                    Image = icon.ToBitmap(),
                    Size = new Size(32, 32),
                    Location = new Point(15, 20),
                    SizeMode = PictureBoxSizeMode.StretchImage
                };

                var version = BuildInfo.MWVersion;
                var year = DateTime.UtcNow.Year;

                var infoTextBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    BorderStyle = BorderStyle.None,
                    Location = new Point(60, 15),
                    Size = new Size(ClientSize.Width - 80, ClientSize.Height - 70),
                    Font = SystemFonts.MessageBoxFont,
                    Text =
    $@"MangoWriter
Version {version}

© {year} Tomasello Software
Author: Luke Tomasello
Email: luke@tomasello.com
Created: July 2025
License: GNU GPL v3 or later. See LICENSE.txt for details.

───────────────

Includes SharpZipLib (MIT)
Originally developed by Mike Krüger.
Past maintainers: John Reilly, David Pierson, Neil McNeight.

Includes Isopoh.Cryptography.Argon2
by Michael Heyman
See THIRD-PARTY-NOTICES.md for bundled software credits."
                };

                var okButton = new Button
                {
                    Text = "OK",
                    DialogResult = DialogResult.OK,
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                    Size = new Size(80, 30),
                    Location = new Point(ClientSize.Width - 95, ClientSize.Height - 45)
                };

                AcceptButton = okButton;

                Controls.Add(picture);
                Controls.Add(infoTextBox);
                Controls.Add(okButton);

                ActiveControl = okButton;
                infoTextBox.SelectionLength = 0;
            }
        }
        public class Support : Form
        {
            private const string KoFiUrl = "https://ko-fi.com/luketomasello";
            private const string SponsorsUrl = "https://github.com/sponsors/Luke-Tomasello";

            public Support()
            {
                Text = "Support MangoWriter";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                ClientSize = new Size(430, 205);
                Font = SystemFonts.MessageBoxFont;

                var asm = Assembly.GetExecutingAssembly();
                using Stream iconStream = asm.GetManifestResourceStream("MangoWriter.favicon.ico");
                Icon icon = new Icon(iconStream, new Size(32, 32));
                var picture = new PictureBox
                {
                    Image = icon.ToBitmap(),
                    Size = new Size(32, 32),
                    Location = new Point(15, 20),
                    SizeMode = PictureBoxSizeMode.StretchImage
                };

                var message = new Label
                {
                    AutoSize = false,
                    Location = new Point(60, 18),
                    Size = new Size(ClientSize.Width - 80, 95),
                    Text =
    "MangoWriter is free and open source (GNU GPL v3) — no ads, no tracking, no paid features.\r\n\r\n" +
    "If it's useful to you, a tip helps support development. Thank you!"
                };

                var koFiButton = new Button { Text = "Tip on Ko-fi", Size = new Size(155, 32), Location = new Point(60, 120) };
                koFiButton.Click += (s, e) => OpenUrl(KoFiUrl);

                var sponsorsButton = new Button { Text = "GitHub Sponsors", Size = new Size(155, 32), Location = new Point(225, 120) };
                sponsorsButton.Click += (s, e) => OpenUrl(SponsorsUrl);

                var closeButton = new Button
                {
                    Text = "Close",
                    DialogResult = DialogResult.Cancel,
                    Size = new Size(80, 28),
                    Location = new Point(ClientSize.Width - 95, ClientSize.Height - 38),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right
                };

                AcceptButton = closeButton;
                CancelButton = closeButton;

                Controls.Add(picture);
                Controls.Add(message);
                Controls.Add(koFiButton);
                Controls.Add(sponsorsButton);
                Controls.Add(closeButton);
                ActiveControl = closeButton;
            }

            private static void OpenUrl(string url)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Couldn't open the link:\r\n" + url + "\r\n\r\n" + ex.Message,
                        "Support MangoWriter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        public enum RedactionSaveChoice
        {
            Overwrite,  // Save & Overwrite original
            Save,       // Save new redacted copy
            SaveAs,     // Save As…
            Cancel      // Cancel
        }

        public static class ShieldDialog
        {
            public static void Show(string message, string title = "Security Alert")
            {
                using (Form form = new Form())
                {
                    form.Text = title;
                    form.FormBorderStyle = FormBorderStyle.FixedDialog;
                    form.StartPosition = FormStartPosition.CenterParent;
                    form.MaximizeBox = false;
                    form.MinimizeBox = false;
                    form.ShowInTaskbar = false;
                    form.Font = SystemFonts.MessageBoxFont;

                    // Define layout constants
                    int padding = 20; // Space around controls
                    int iconWidth = 48;
                    int iconHeight = 48;
                    int buttonWidth = 80;
                    int buttonHeight = 30;
                    int maxLabelWidth = 400; // Maximum width before text wraps

                    // Create controls
                    var iconBox = new PictureBox
                    {
                        Image = LoadIcon("MangoWriter.shield-warning.ico"),
                        SizeMode = PictureBoxSizeMode.CenterImage,
                        Width = iconWidth,
                        Height = iconHeight,
                        Left = padding,
                        Top = padding
                    };

                    var messageLabel = new Label
                    {
                        Text = message,
                        AutoSize = false,
                        Left = iconBox.Right + padding,
                        Top = padding
                    };

                    // Measure text size with wrapping and newlines
                    Size textSize = TextRenderer.MeasureText(
                        message,
                        form.Font,
                        new Size(maxLabelWidth, 0), // Max width, unlimited height
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl // Wrap and respect newlines
                    );

                    // Set label size with some padding
                    messageLabel.Width = Math.Min(textSize.Width + 10, maxLabelWidth);
                    messageLabel.Height = textSize.Height + 10;

                    var okButton = new Button
                    {
                        Text = "OK",
                        DialogResult = DialogResult.OK,
                        Width = buttonWidth,
                        Height = buttonHeight
                    };

                    // Calculate form size based on controls
                    int formWidth = Math.Max(
                        300, // Minimum width
                        messageLabel.Right + padding
                    );
                    int formHeight = Math.Max(
                        150, // Minimum height
                        Math.Max(iconBox.Bottom, messageLabel.Bottom) + buttonHeight + 2 * padding
                    );

                    // Set form size
                    form.ClientSize = new Size(formWidth, formHeight);

                    // Position button at bottom-right
                    okButton.Left = form.ClientSize.Width - buttonWidth - padding;
                    okButton.Top = form.ClientSize.Height - buttonHeight - padding;

                    // Add controls
                    form.Controls.Add(iconBox);
                    form.Controls.Add(messageLabel);
                    form.Controls.Add(okButton);
                    form.AcceptButton = okButton;

                    // Show dialog
                    form.ShowDialog();
                }
            }

            private static Image LoadIcon(string resourceName)
            {
                return LoadEmbeddedIcon32(resourceName);
            }

            private static Image LoadEmbeddedIcon32(string resourceName)
            {
                using var stream = typeof(ShieldDialog).Assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                    throw new InvalidOperationException($"Resource not found: {resourceName}");
                using var icon = new Icon(stream);
                return icon.ToBitmap();
            }
        }
        public static class ShieldDialogQuery
        {
            public static DialogResult Show(string message, string title = "Security Alert", int? width = null, int? height = null, params (string Text, DialogResult Result)[] buttons)
            {
                using (Form form = new Form())
                {
                    form.Text = title;
                    form.FormBorderStyle = FormBorderStyle.FixedDialog;
                    form.StartPosition = FormStartPosition.CenterParent;
                    form.MaximizeBox = false;
                    form.MinimizeBox = false;
                    form.ShowInTaskbar = false;
                    form.Font = SystemFonts.MessageBoxFont;

                    // Measure message size
                    using var g = form.CreateGraphics();
                    var font = SystemFonts.MessageBoxFont;
                    var maxWidth = width ?? 400;
                    var size = g.MeasureString(message, font, maxWidth);
                    int labelWidth = (int)size.Width + 10; // Reduced padding
                    int labelHeight = (int)size.Height; // No extra padding
                    int iconWidth = 48;
                    int iconHeight = 48;
                    int buttonHeight = 35; // Reduced for tighter layout
                    int padding = 10; // Reduced for compactness

                    // Calculate form size
                    int formWidth = width ?? Math.Max(420, labelWidth + iconWidth + padding * 3);
                    int formHeight = height ?? (Math.Max(labelHeight, iconHeight) + buttonHeight + padding * 2);
                    form.ClientSize = new Size(formWidth, formHeight);

                    var iconBox = new PictureBox
                    {
                        Image = LoadIcon("MangoWriter.shield-warning.ico"),
                        SizeMode = PictureBoxSizeMode.CenterImage,
                        Width = iconWidth,
                        Height = iconHeight,
                        Left = padding,
                        Top = padding
                    };
                    var messageLabel = new Label
                    {
                        Text = message,
                        AutoSize = false,
                        Width = formWidth - iconWidth - padding * 3,
                        Height = labelHeight,
                        Left = iconWidth + padding * 2,
                        Top = padding
                    };
                    form.Controls.Add(iconBox);
                    form.Controls.Add(messageLabel);

                    // Dynamically create buttons
                    int buttonCount = buttons.Length;
                    int spacing = 10;
                    int totalWidth = buttonCount * 90 + (buttonCount - 1) * spacing;
                    int startX = (form.ClientSize.Width - totalWidth) / 2;
                    int buttonY = form.ClientSize.Height - buttonHeight;
                    foreach (var (text, result) in buttons)
                    {
                        using var gfx = form.CreateGraphics();
                        var buttonFont = SystemFonts.MessageBoxFont;
                        var textSize = gfx.MeasureString(text, buttonFont);
                        int btnWidth = Math.Max(90, (int)textSize.Width + 10); // Minimum 90, plus padding
                        var btn = new Button
                        {
                            Text = text,
                            DialogResult = result,
                            Size = new Size(btnWidth, 32),
                            Left = startX,
                            Top = buttonY,
                            TextAlign = ContentAlignment.MiddleCenter,
                            FlatStyle = FlatStyle.Standard,
                            Font = SystemFonts.MessageBoxFont
                        };
                        form.Controls.Add(btn);
                        startX += btnWidth + spacing;
                        if (result == DialogResult.OK)
                            form.AcceptButton = btn;
                        else if (result == DialogResult.Cancel)
                            form.CancelButton = btn;
                    }

                    return form.ShowDialog();
                }
            }

            private static Image LoadIcon(string resourceName)
            {
                using var stream = typeof(ShieldDialogQuery).Assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                    throw new InvalidOperationException($"Resource not found: {resourceName}");

                using var icon = new Icon(stream);
                return icon.ToBitmap();
            }
        }

        public class SecurityReminderDialog : Form
        {
            public SecurityReminderDialog()
            {
                this.Text = "Security Reminder";
                this.FormBorderStyle = FormBorderStyle.FixedDialog;
                this.StartPosition = FormStartPosition.CenterParent;
                this.ClientSize = new Size(480, 180);
                this.MaximizeBox = false;
                this.MinimizeBox = false;
                this.ShowInTaskbar = false;

                var icon = new PictureBox
                {
                    Image = LoadIcon("MangoWriter.shield-warning.ico"),
                    Size = new Size(32, 32),
                    Location = new Point(20, 20),
                    SizeMode = PictureBoxSizeMode.StretchImage
                };

                var message = new Label
                {
                    Text = "Please choose a secure location (ideally on a removable USB drive).\n\n" +
                           "Keyfiles act as a second factor — losing it means losing access to encrypted documents.\n\n" +
                           "We recommend keeping a backup of your keyfile in a separate secure location.",
                    AutoSize = false,
                    Location = new Point(70, 20),
                    Size = new Size(380, 110),
                    Font = new Font("Segoe UI", 9),
                };

                var okButton = new Button
                {
                    Text = "OK",
                    DialogResult = DialogResult.OK,
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                    Location = new Point(ClientSize.Width - 90, ClientSize.Height - 40),
                    Size = new Size(75, 25)
                };

                this.Controls.Add(icon);
                this.Controls.Add(message);
                this.Controls.Add(okButton);

                this.AcceptButton = okButton;
            }

            private static Image LoadIcon(string resourceName)
            {
                return LoadEmbeddedIcon32(resourceName);
            }

            private static Image LoadEmbeddedIcon32(string resourceName)
            {
                using var stream = typeof(SecurityReminderDialog).Assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                    throw new InvalidOperationException($"Resource not found: {resourceName}");

                using var icon = new Icon(stream);
                return icon.ToBitmap();
            }

            public static void ShowReminder(IWin32Window owner = null)
            {
                using var dialog = new SecurityReminderDialog();
                dialog.ShowDialog(owner);
            }
        }
    }
}
