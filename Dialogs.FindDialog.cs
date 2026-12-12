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

using MangoWriter.Search;
using System.Diagnostics;
using System.Text.RegularExpressions;
using static MangoWriter.MainForm;
using static Utilities.Utilities;

namespace MangoWriter
{
    public static partial class Dialogs
    {
        public partial class FindDialog : Form
        {
            public TextBoxBase TargetTextBox { get; set; }
            private TextBox txtFindWhat;
            public CheckBox chkMatchCase;
            public CheckBox chkWholeWord;
            private CheckBox chkRegularExpression; // New field for Regular Expression checkbox
            private LinkLabel lnkHelpFind; // New field for '?' link
            private Button btnFindNext;
            private Button btnCancel;
            private RadioButton radioDown;
            public RadioButton radioUp;
            private RadioButton radioFullDocument;
            private int? _wholeDocOriginIndex = null;
            private bool _hadHit = false;
            private TextSearchLinewise _searcher = new TextSearchLinewise();
            public string FindText => txtFindWhat.Text;
            public void FindNext() => btnFindNext.PerformClick();

            public FindDialog(RichTextBox rtb)
            {
                TargetTextBox = rtb;
                InitializeComponent();

                if (TargetTextBox is RichTextBox)
                    rtb.SelectionChanged += TargetTextBox_SelectionChanged;
            }
            private void TargetTextBox_SelectionChanged(object sender, EventArgs e)
            {
                if (IsSelectionSuppressed) return;          // programmatic: ignore
                _wholeDocOriginIndex = null;                // user-initiated: clear origin
                _searcher.ClearState();
            }
            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                if (TargetTextBox is RichTextBox rtb)
                    rtb.SelectionChanged -= TargetTextBox_SelectionChanged;  // (+ any others you hooked)
                base.OnFormClosed(e);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.F3)
                {
                    if (Owner is MainForm mainForm)
                    {
                        mainForm.OnFindNext(this, EventArgs.Empty);
                        return true;
                    }
                }
                else if (keyData == (Keys.F3 | Keys.Shift))
                {
                    if (Owner is MainForm mainForm)
                    {
                        mainForm.OnFindPrevious(this, EventArgs.Empty);
                        return true;
                    }
                }

                return base.ProcessCmdKey(ref msg, keyData);
            }

            private void InitializeComponent()
            {
                this.Text = "Find";
                this.FormBorderStyle = FormBorderStyle.FixedDialog;
                this.StartPosition = FormStartPosition.CenterParent;
                this.ClientSize = new System.Drawing.Size(400, 190); // Unchanged
                this.MaximizeBox = false;
                this.MinimizeBox = false;
                Label lblFind = new Label { Text = "Find what:", Left = 10, Top = 15, Width = 80 };
                txtFindWhat = new TextBox { Left = 100, Top = 12, Width = 280 };
                chkMatchCase = new CheckBox { Text = "Match case", Left = 100, Top = 45 };
                chkWholeWord = new CheckBox { Text = "Whole word", Left = 220, Top = 45 };
                chkRegularExpression = new CheckBox { Text = "Regular Expression", Left = 100, Top = 65, Width = 125, Anchor = AnchorStyles.Left };
                lnkHelpFind = new LinkLabel
                {
                    Text = "?",
                    Left = 223,
                    Top = 68,
                    Width = 20,
                    Height = 20,
                    LinkBehavior = LinkBehavior.AlwaysUnderline,
                    Enabled = false
                };
                Label lblDirection = new Label { Text = "Direction:", Left = 10, Top = 105, Width = 80 };
                radioDown = new RadioButton { Text = "Down", Left = 100, Top = 101, Width = 56, Checked = true };
                radioUp = new RadioButton { Text = "Up", Left = 100, Top = 123 };
                radioFullDocument = new RadioButton { Text = "Full Document", Left = 180 - 20, Top = 101 }; // To right of Down
                btnFindNext = new Button { Text = "Find Next", Left = 200, Top = 150, Width = 85 };
                btnCancel = new Button { Text = "Cancel", Left = 295, Top = 150, Width = 85 };
                btnFindNext.Click += btnFindNext_Click;
                btnCancel.Click += (s, e) => this.Close();
                chkRegularExpression.CheckedChanged += chkRegularExpression_CheckedChanged;
                lnkHelpFind.LinkClicked += lnkHelpFind_LinkClicked;
                this.AcceptButton = btnFindNext;
                this.CancelButton = btnCancel;
                this.Controls.AddRange(new Control[]
                {
            lblFind, txtFindWhat, chkMatchCase, chkWholeWord, chkRegularExpression,
            lnkHelpFind, lblDirection, radioDown, radioUp, radioFullDocument,
            btnFindNext, btnCancel
                });
            }
            private void chkRegularExpression_CheckedChanged(object sender, EventArgs e)
            {
                bool rx = chkRegularExpression.Checked;

                // keep help link behavior
                lnkHelpFind.Enabled = rx;

                // placeholder + color
                if (rx)
                {
                    txtFindWhat.PlaceholderText = "Enter regular expression...";
                    txtFindWhat.BackColor = Color.LightYellow;
                    // leave existing text as-is; if empty, placeholder will show
                }
                else
                {
                    txtFindWhat.PlaceholderText = string.Empty;      // clear placeholder
                    txtFindWhat.BackColor = SystemColors.Window;     // restore default
                }
            }

            private RegexHelpDialog _helpDlg = null;
            private void lnkHelpFind_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
            {
                // Choose which RTF to show based on context
                var which = SelectRtf.RegEx_Generic;

                _helpDlg?.Close();
                _helpDlg = new RegexHelpDialog(which);
                _helpDlg.Show(this); // modeless
            }

            private void btnFindNext_Click(object sender, EventArgs e)
            {
                Debug.WriteLine("FindDialog: btnFindNext_Click invoked");

                // Temporarily mark any selection changes as *programmatic*. Our SelectionChanged handler
                // treats user-initiated moves (mouse/keyboard) as a signal to reset Whole-Document search
                // state (_wholeDocOriginIndex, _searcher.ClearState). During Find Next we change the
                // selection ourselves; suppressing prevents that handler from firing its reset logic.
                // The IDisposable ensures the flag is restored even on early returns/exceptions.
                using var _ = SuppressSelection();

                switch (CheckWorkReady())
                {
                    case WorkReady.OK:
                        break; // continue
                    case WorkReady.NoDocument:
                        SetStatusText("The document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find.", temporary: true, StatusMode.Warning);
                        return;
                }

                string text = TargetTextBox.Text;
                string literalText = txtFindWhat.Text;
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isRegex = chkRegularExpression.Checked;

                var mode = GetModeFromOptions(
                    down: radioDown.Checked,
                    up: radioUp.Checked,
                    wholeDocument: radioFullDocument.Checked);

                // caret for this click
                bool forward = (mode != SearchMode.Up);
                int start = forward
                    ? TargetTextBox.SelectionStart + TargetTextBox.SelectionLength
                    : TargetTextBox.SelectionStart;

                if (_wholeDocOriginIndex == null)
                    Debug.WriteLine("FindDialog: _wholeDocOriginIndex == null");

                // stable wrap boundary only for WholeDocument
                int originalStart = (mode == SearchMode.WholeDocument)
                    ? (_wholeDocOriginIndex ??= start)
                    : start;

                Debug.WriteLine($"FindDialog: originalStart:{originalStart}, _wholeDocOriginIndex:{_wholeDocOriginIndex}");

                // if not WholeDocument, ensure origin isn't lingering
                if (mode != SearchMode.WholeDocument)
                {
                    _wholeDocOriginIndex = null;
                    _searcher.ClearState();
                }

                int bestIdx = -1, bestLen = 0;
                bool wrapped = false;

                if (!string.IsNullOrEmpty(literalText))
                {
                    try
                    {
                        var lines = TextSearchLinewise.EnumeratePhysicalLines(text);

                        if (_searcher.TryFindNextLiteralOrRegex_Linewise(
                                text: text,
                                lines: lines,
                                query: literalText,
                                isRegex: isRegex,
                                wholeWord: wholeWord,
                                matchCase: matchCase,
                                mode: mode,
                                start: start,
                                originalStart: originalStart,
                                out int idx, out int len))
                        {
                            _hadHit = true; // for selecting an appropriate "not found" message later
                            bestIdx = idx;
                            bestLen = len;

                            if (mode == SearchMode.WholeDocument)
                                wrapped = (bestIdx < originalStart);

                            Debug.WriteLine($"[FindDialog] match found: index={bestIdx}, length={bestLen}, wrapped={wrapped}");
                        }
                        else
                        {
                            ;
                        }
                    }
                    catch (ArgumentException)
                    {
                        SetStatusText("Invalid regular expression.", temporary: true, StatusMode.Error);
                        MessageBox.Show("Invalid regular expression.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        Debug.WriteLine("[FindDialog] Regex timeout");
                    }
                }

                if (bestIdx != -1)
                {
                    TargetTextBox.SelectionStart = bestIdx;
                    TargetTextBox.SelectionLength = bestLen;

                    if (TargetTextBox is RichTextBox rtb)
                    {
                        var client = rtb.ClientRectangle;
                        var p0 = rtb.GetPositionFromCharIndex(bestIdx);
                        var p1 = rtb.GetPositionFromCharIndex(bestIdx + bestLen);
                        bool visible = p0.Y >= 0 && p0.Y < client.Height &&
                                       p1.Y >= 0 && p1.Y < client.Height &&
                                       p0.X >= 0 && p0.X < client.Width &&
                                       p1.X >= 0 && p1.X < client.Width;
                        if (!visible) rtb.ScrollToCaret();
                    }
                    TargetTextBox.Focus();
                }
                else
                {
                    // If WholeDocument hit the boundary (or nothing exists), clear origin so the next click starts a new session.
                    if (mode == SearchMode.WholeDocument)
                    {
                        _wholeDocOriginIndex = null;
                        _searcher.ClearState();
                    }

                    string msg;

                    if (!_hadHit)
                    {
                        msg = "Text not found.";
                    }
                    else
                    {
                        switch (mode)
                        {
                            case SearchMode.Up:
                                msg = "No more matches searching up.";
                                break;
                            case SearchMode.Down:
                                msg = "No more matches searching down.";
                                break;
                            case SearchMode.WholeDocument:
                                msg = "Reached the starting point. No more matches.";
                                break;
                            default:
                                msg = "Text not found.";
                                break;
                        }
                    }

                    SetStatusText(msg, temporary: true, StatusMode.Information);
                    MessageBox.Show(msg, "Find", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _hadHit = false;
                }
            }

            #region Supression Management
            // Temporarily mark any selection changes as *programmatic*. Our SelectionChanged handler
            // treats user-initiated moves (mouse/keyboard) as a signal to reset Whole-Document search
            // state (_wholeDocOriginIndex, _searcher.ClearState). During Find Next we change the
            // selection ourselves; suppressing prevents that handler from firing its reset logic.
            // The IDisposable ensures the flag is restored even on early returns/exceptions.
            // Usage: using var _ = SuppressSelection();

            // Field(s)
            private int _suppressSelDepth;
            private bool IsSelectionSuppressed => _suppressSelDepth > 0;

            // Scope factory
            private IDisposable SuppressSelection() => new SelectionSuppressionScope(this);

            // Disposable cookie
            private sealed class SelectionSuppressionScope : IDisposable
            {
                private readonly FindDialog _owner;
                private bool _disposed;

                public SelectionSuppressionScope(FindDialog owner)
                {
                    _owner = owner;
                    _owner._suppressSelDepth++;            // enter
                }

                public void Dispose()
                {
                    if (_disposed) return;
                    _disposed = true;
                    if (_owner._suppressSelDepth > 0)
                        _owner._suppressSelDepth--;        // leave (nested-safe)
                }
            }

            #endregion Supression Management
            public enum WorkReady
            {
                OK,
                NoDocument,   // document is empty
                NothingToDo   // no presets enabled, and no literal text provided
            }

            // Call this at the very start of Find Next / Replace / Redact / ReplaceAll / RedactAll.
            private WorkReady CheckWorkReady(bool treatWhitespaceDocAsEmpty = true)
            {
                // --- Document check (cheap fast-path first) ---
                if (TargetTextBox == null || TargetTextBox.TextLength == 0)
                    return WorkReady.NoDocument;

                if (treatWhitespaceDocAsEmpty)
                {
                    // Only pay this cost if there is some text length
                    // and the caller wants whitespace-only treated as empty.
                    if (string.IsNullOrWhiteSpace(TargetTextBox.Text))
                        return WorkReady.NoDocument;
                }

                // --- Work to do? ---
                bool hasLiteral = !string.IsNullOrWhiteSpace(txtFindWhat.Text);
                bool hasPresets = false;

                return (hasLiteral || hasPresets)
                    ? WorkReady.OK
                    : WorkReady.NothingToDo;
            }
            private void SetStatusText(string text = null, bool temporary = false, StatusMode mode = StatusMode.Normal)
            {
                var main = this.Owner as MainForm ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
                main?.SetStatusText(text, temporary, mode);
                Application.DoEvents();  // 🫙 flushes WM_PAINT etc.
            }
        }
    }
}