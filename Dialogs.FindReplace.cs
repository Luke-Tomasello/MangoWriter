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
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using static MangoWriter.MainForm;
using static Utilities.Utilities;

namespace MangoWriter
{
    public static partial class Dialogs
    {
        public partial class FindReplaceDialog : Form
        {
            private TextBoxBase TargetTextBox { get; set; }
            private TextBox txtFindWhat;
            private TextBox txtReplaceWith;
            public CheckBox chkMatchCase;
            public CheckBox chkWholeWord;
            private CheckBox chkRegularExpression;
            private LinkLabel lnkRegexHelp;
            private Button btnFindNext;
            private Button btnReplace;
            private Button btnReplaceAll;
            private Button btnCancel;
            private RadioButton radioDown;
            public RadioButton radioUp;
            private Label lblFind;
            private Label lblReplace;
            private Panel pnlInputs;
            private Label lblDirection;
            private RadioButton radioFullDocument;
            private bool _suppressRegexEvents;
            private string _lastRegexText = "";
            private RegexHelpDialog _regexHelpDlg = null;
            private int? _wholeDocOriginIndex = null;
            private bool _hadHit = false;
            private TextSearchLinewise _searcher = new TextSearchLinewise();
            public string FindText => txtFindWhat.Text;

            #region Windows API for RichTextBox manipulation
            private const int WM_USER = 0x0400;
            private const int EM_SETTEXTEX = WM_USER + 97;
            private const int EM_EXSETSEL = WM_USER + 55;
            private const int WM_SETREDRAW = 0x000B;

            private struct SETTEXTEX
            {
                public uint flags;
                public uint codepage;
            }

            private struct CHARRANGE
            {
                public int cpMin;
                public int cpMax;
            }

            private const uint ST_DEFAULT = 0;
            private const uint ST_KEEPUNDO = 1;
            const uint CP_UNICODE = 1200;

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

            private const int EM_GETEVENTMASK = 0x0400 + 59;
            private const int EM_SETEVENTMASK = 0x0400 + 69;
            private const int EM_STOPGROUPTYPING = 0x0400 + 88;
            private const uint RDW_INVALIDATE = 0x0001;
            private const uint RDW_ERASE = 0x0004;
            private const uint RDW_ALLCHILDREN = 0x0080;
            private const uint RDW_UPDATENOW = 0x0100;
            private const uint RDW_FRAME = 0x0400;

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

            [DllImport("user32.dll", CharSet = CharSet.Auto)]
            private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

            private const int EM_SETMODIFY = 0x00B9;
            #endregion Windows API for RichTextBox manipulation

            public FindReplaceDialog(RichTextBox rtb)
            {
                TargetTextBox = rtb;
                InitializeComponent();
                if (TargetTextBox is RichTextBox)
                    rtb.SelectionChanged += TargetTextBox_SelectionChanged;
            }

            private void TargetTextBox_SelectionChanged(object sender, EventArgs e)
            {
                if (IsSelectionSuppressed) return;
                _wholeDocOriginIndex = null;
                _searcher.ClearState();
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

            private const int InputsWidth = 280;
            private void InitializeComponent()
            {
                this.Text = "Find and Replace";
                this.FormBorderStyle = FormBorderStyle.FixedDialog;
                this.StartPosition = FormStartPosition.CenterParent;
                this.ClientSize = new Size(400, 225);
                this.MaximizeBox = false;
                this.MinimizeBox = false;
                lblFind = new Label
                {
                    Text = "Find what:",
                    Left = 10,
                    Top = 15,
                    Width = 80,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left
                };
                lblReplace = new Label
                {
                    Text = "Replace with:",
                    Left = 10,
                    Top = 45,
                    Width = 80,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left
                };
                pnlInputs = new Panel
                {
                    Left = 100,
                    Top = 8,
                    Width = InputsWidth,
                    Height = 70,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left,
                    TabStop = false
                };
                txtFindWhat = new TextBox
                {
                    Left = 0,
                    Top = 4,
                    Width = InputsWidth,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left,
                    MinimumSize = new Size(InputsWidth, 0),
                    MaximumSize = new Size(InputsWidth, 0)
                };
                txtReplaceWith = new TextBox
                {
                    Left = 0,
                    Top = 34,
                    Width = InputsWidth,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left,
                    MinimumSize = new Size(InputsWidth, 0),
                    MaximumSize = new Size(InputsWidth, 0)
                };
                pnlInputs.Controls.Add(txtFindWhat);
                pnlInputs.Controls.Add(txtReplaceWith);
                chkMatchCase = new CheckBox { Text = "Match case", Left = 100, Top = 75, Anchor = AnchorStyles.Left };
                chkWholeWord = new CheckBox { Text = "Whole word", Left = 220, Top = 75, Anchor = AnchorStyles.Left };
                chkRegularExpression = new CheckBox { Text = "Regular Expression", Left = 100, Top = 95, Width = 125, Anchor = AnchorStyles.Left };
                lnkRegexHelp = new LinkLabel
                {
                    Left = 223,
                    Top = 95,
                    Width = 20,
                    Height = 20,
                    Enabled = false,
                    AutoSize = false,
                    Size = new Size(22, 22),
                    Text = "?",
                    TextAlign = ContentAlignment.MiddleCenter,
                    Cursor = Cursors.Hand,
                    LinkBehavior = LinkBehavior.NeverUnderline,
                    TabStop = true
                };
                lblDirection = new Label { Text = "Direction:", Left = 10, Top = 133, Width = 80, Anchor = AnchorStyles.Left };
                radioDown = new RadioButton { Text = "Down", Left = 100, Top = 131, Width = 56, Checked = true, Anchor = AnchorStyles.Left };
                radioUp = new RadioButton { Text = "Up", Left = 100, Top = 153, Anchor = AnchorStyles.Left };
                radioFullDocument = new RadioButton { Text = "Full Document", Left = 180 - 20, Top = 131, Anchor = AnchorStyles.Left };
                btnFindNext = new Button { Text = "Find Next", Left = 10, Top = 190, Width = 80, Anchor = AnchorStyles.Left };
                btnReplace = new Button { Text = "Replace", Left = 100, Top = 190, Width = 80, Anchor = AnchorStyles.Left };
                btnReplaceAll = new Button { Text = "Replace All", Left = 190, Top = 190, Width = 80, Anchor = AnchorStyles.Left };
                btnCancel = new Button { Text = "Cancel", Left = 280, Top = 190, Width = 80, Anchor = AnchorStyles.Left };
                this.Controls.AddRange(new Control[]
                {
                    lblFind, lblReplace, pnlInputs,
                    chkMatchCase, chkWholeWord, chkRegularExpression, lnkRegexHelp,
                    lblDirection, radioDown, radioUp, radioFullDocument,
                    btnFindNext, btnReplace, btnReplaceAll, btnCancel
                });
                btnFindNext.Click += btnFindNext_Click;
                btnReplace.Click += btnReplace_Click;
                btnReplaceAll.Click += btnReplaceAll_Click;
                btnCancel.Click += (s, e) => this.Close();
                chkRegularExpression.CheckedChanged += chkRegularExpression_CheckedChanged;
                lnkRegexHelp.LinkClicked += LnkRegexHelpLinkClicked;
                this.AcceptButton = btnFindNext;
                this.CancelButton = btnCancel;
            }

            private void chkRegularExpression_CheckedChanged(object sender, EventArgs e)
            {
                if (_suppressRegexEvents) return;
                _suppressRegexEvents = true;
                if (chkRegularExpression.Checked)
                {
                    txtFindWhat.Text = _lastRegexText;
                }
                else
                {
                    _lastRegexText = txtFindWhat.Text;
                }
                UpdateRegexUI();
                _suppressRegexEvents = false;
            }

            private void UpdateRegexUI()
            {
                if (chkRegularExpression.Checked)
                {
                    txtFindWhat.PlaceholderText = "Enter regular expression...";
                    txtFindWhat.BackColor = Color.LightYellow;
                    lnkRegexHelp.Enabled = true;
                }
                else
                {
                    txtFindWhat.PlaceholderText = string.Empty;
                    txtFindWhat.BackColor = SystemColors.Window;
                    lnkRegexHelp.Enabled = false;
                }
            }

            private void LnkRegexHelpLinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
            {
                _regexHelpDlg?.Close();
                _regexHelpDlg = new RegexHelpDialog(SelectRtf.RegEx_Generic);
                _regexHelpDlg.Show(this);
            }

            private void btnFindNext_Click(object sender, EventArgs e)
            {
                using var _ = SuppressSelection();
                switch (CheckWorkReady())
                {
                    case WorkReady.OK:
                        break;
                    case WorkReady.NoDocument:
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find.", temporary: true, StatusMode.Warning);
                        return;
                }

                string text = TargetTextBox.Text;
                string literal_text = txtFindWhat.Text;
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isRegex = chkRegularExpression.Checked;
                var mode = GetModeFromOptions(
                    down: radioDown.Checked,
                    up: radioUp.Checked,
                    wholeDocument: radioFullDocument.Checked);
                bool forward = (mode != SearchMode.Up);
                int start = forward
                    ? TargetTextBox.SelectionStart + TargetTextBox.SelectionLength
                    : TargetTextBox.SelectionStart;
                int originalStart = (mode == SearchMode.WholeDocument)
                    ? (_wholeDocOriginIndex ??= start)
                    : start;
                if (mode != SearchMode.WholeDocument)
                {
                    _wholeDocOriginIndex = null;
                    _searcher.ClearState();
                }

                int bestIdx = -1, bestLen = 0;
                if (!string.IsNullOrEmpty(literal_text))
                {
                    try
                    {
                        var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                        if (_searcher.TryFindNextLiteralOrRegex_Linewise(
                                text: text,
                                lines: lines,
                                query: literal_text,
                                isRegex: isRegex,
                                wholeWord: wholeWord,
                                matchCase: matchCase,
                                mode: mode,
                                start: start,
                                originalStart: originalStart,
                                out int idx, out int len))
                        {
                            _hadHit = true;
                            bestIdx = idx;
                            bestLen = len;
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
                        Debug.WriteLine("Regex timeout in FindNext");
                    }
                }

                if (bestIdx != -1)
                {
                    TargetTextBox.SelectionStart = bestIdx;
                    TargetTextBox.SelectionLength = bestLen;
                    if (TargetTextBox is RichTextBox rtb)
                    {
                        var clientRect = rtb.ClientRectangle;
                        var p0 = rtb.GetPositionFromCharIndex(bestIdx);
                        var p1 = rtb.GetPositionFromCharIndex(bestIdx + bestLen);
                        bool isVisible =
                            p0.Y >= 0 && p0.Y < clientRect.Height &&
                            p1.Y >= 0 && p1.Y < clientRect.Height &&
                            p0.X >= 0 && p0.X < clientRect.Width &&
                            p1.X >= 0 && p1.X < clientRect.Width;
                        if (!isVisible) rtb.ScrollToCaret();
                    }
                    TargetTextBox.Focus();
                }
                else
                {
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
                        msg = mode switch
                        {
                            SearchMode.Up => "No more matches searching up.",
                            SearchMode.Down => "No more matches searching down.",
                            SearchMode.WholeDocument => "Reached the starting point. No more matches.",
                            _ => "Text not found."
                        };
                    }
                    SetStatusText(msg, temporary: true, StatusMode.Information);
                    MessageBox.Show(msg, "Find", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _hadHit = false;
                }
            }

            private void btnReplace_Click(object sender, EventArgs e)
            {
                using var _ = SuppressSelection();
                switch (CheckWorkReady())
                {
                    case WorkReady.OK:
                        break;
                    case WorkReady.NoDocument:
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find.", temporary: true, StatusMode.Warning);
                        return;
                }

                var rtb = TargetTextBox;
                string text = rtb.Text;
                string literal_text = txtFindWhat.Text;
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isRegex = chkRegularExpression.Checked;
                var mode = GetModeFromOptions(
                    down: radioDown.Checked,
                    up: radioUp.Checked,
                    wholeDocument: radioFullDocument.Checked);
                bool forward = (mode != SearchMode.Up);
                int start = forward
                    ? rtb.SelectionStart + rtb.SelectionLength
                    : rtb.SelectionStart;
                int originalStart = (mode == SearchMode.WholeDocument)
                    ? (_wholeDocOriginIndex ??= start)
                    : start;
                if (mode != SearchMode.WholeDocument)
                {
                    _wholeDocOriginIndex = null;
                    _searcher.ClearState();
                }

                int selStart = rtb.SelectionStart;
                int selLen = rtb.SelectionLength;
                string selected = rtb.SelectedText;
                bool selIsLiteral = false;
                if (!string.IsNullOrEmpty(literal_text) && selLen > 0)
                {
                    try
                    {
                        var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                        if (_searcher.TryFindNextLiteralOrRegex_Linewise(
                                text: text,
                                lines: lines,
                                query: literal_text,
                                isRegex: isRegex,
                                wholeWord: wholeWord,
                                matchCase: matchCase,
                                mode: SearchMode.Down,
                                start: selStart,
                                originalStart: selStart,
                                out int idx, out int len))
                        {
                            _hadHit = true;
                            selIsLiteral = (idx == selStart && len == selLen);
                        }
                    }
                    catch (ArgumentException)
                    {
                        MessageBox.Show("Invalid regular expression.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                    }
                }

                if (selIsLiteral)
                {
                    string repl = txtReplaceWith.Text;
                    rtb.SelectedText = repl;
                    int newLen = repl.Length;
                    rtb.Select(selStart, newLen);
                    if (mode == SearchMode.WholeDocument && _wholeDocOriginIndex is int origin)
                    {
                        int delta = newLen - selLen;
                        if (delta != 0 && selStart < origin)
                            _wholeDocOriginIndex = origin + delta;
                    }
                    btnFindNext.PerformClick();
                }
                else
                {
                    btnFindNext.PerformClick();
                }
            }

            private void btnReplaceAll_Click(object sender, EventArgs e)
            {
                switch (CheckWorkReady())
                {
                    case WorkReady.OK:
                        break;
                    case WorkReady.NoDocument:
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find.", temporary: true, StatusMode.Warning);
                        return;
                }

                var rtb = TargetTextBox as RichTextBox;
                if (rtb == null) return;
                string text = rtb.Text;
                string literal_text = txtFindWhat.Text;
                bool matchCase = chkMatchCase.Checked;
                bool wholeWord = chkWholeWord.Checked;
                bool isRegex = chkRegularExpression.Checked;

                if (string.IsNullOrEmpty(literal_text))
                {
                    SetStatusText("Replaced 0 items.", temporary: true, StatusMode.Information);
                    return;
                }

                List<(int index, int length)> matches;
                try
                {
                    var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                    matches = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                        text: text,
                        lines: lines,
                        query: literal_text,
                        isRegex: isRegex,
                        wholeWord: wholeWord,
                        matchCase: matchCase);
                }
                catch (ArgumentException)
                {
                    MessageBox.Show("Invalid regular expression.", "Replace", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                catch (RegexMatchTimeoutException)
                {
                    matches = new List<(int index, int length)>();
                }

                if (matches.Count == 0)
                {
                    SetStatusText("Replaced 0 items.", temporary: true, StatusMode.Information);
                    return;
                }

                matches.Sort((a, b) => a.index.CompareTo(b.index));
                int totalCount = matches.Count;
                var sb = new StringBuilder(text.Length);
                int cursor = 0;
                foreach (var (i, len) in matches)
                {
                    if (i < cursor) continue;
                    sb.Append(text, cursor, i - cursor);
                    sb.Append(txtReplaceWith.Text);
                    cursor = i + len;
                }
                sb.Append(text, cursor, text.Length - cursor);
                string newText = sb.ToString();

                int firstVisibleLine = 0;
                SetStatusText("Replacing...", temporary: false, StatusMode.Information);
                var sw = Stopwatch.StartNew();
                ApplyWholeDocumentChange_NotepadStyle(rtb, newText, out firstVisibleLine);
                MarkAsDirty(rtb);
                sw.Stop();
                var ms = sw.ElapsedMilliseconds;
                SetStatusText($"Replaced {totalCount} item{(totalCount == 1 ? "" : "s")}. In {ms} ms. Press Ctrl+Z to undo.",
                              temporary: true, StatusMode.Success);
            }

            #region Suppression Management
            private int _suppressSelDepth;
            private bool IsSelectionSuppressed => _suppressSelDepth > 0;
            private IDisposable SuppressSelection() => new SelectionSuppressionScope(this);

            private sealed class SelectionSuppressionScope : IDisposable
            {
                private readonly FindReplaceDialog _owner;
                private bool _disposed;

                public SelectionSuppressionScope(FindReplaceDialog owner)
                {
                    _owner = owner;
                    _owner._suppressSelDepth++;
                }

                public void Dispose()
                {
                    if (_disposed) return;
                    _disposed = true;
                    if (_owner._suppressSelDepth > 0)
                        _owner._suppressSelDepth--;
                }
            }
            #endregion Suppression Management

            public enum WorkReady
            {
                OK,
                NoDocument,
                NothingToDo
            }

            private WorkReady CheckWorkReady(bool treatWhitespaceDocAsEmpty = true)
            {
                if (TargetTextBox == null || TargetTextBox.TextLength == 0)
                    return WorkReady.NoDocument;
                if (treatWhitespaceDocAsEmpty)
                {
                    if (string.IsNullOrWhiteSpace(TargetTextBox.Text))
                        return WorkReady.NoDocument;
                }
                bool hasLiteral = !string.IsNullOrWhiteSpace(txtFindWhat.Text);
                return hasLiteral ? WorkReady.OK : WorkReady.NothingToDo;
            }

            public static IEnumerable<(int line, int start, string text)> EnumerateLinesWithStarts(TextBoxBase rtb)
            {
                if (rtb == null) yield break;
                var lines = rtb.Lines;
                for (int i = 0; i < lines.Length; i++)
                {
                    int start = rtb.GetFirstCharIndexFromLine(i);
                    if (start < 0) continue;
                    yield return (i, start, lines[i]);
                }
            }

            private static bool IsWholeWordMatch(string text, int index, int length)
            {
                if (text is null || index < 0 || length <= 0 || index + length > text.Length)
                    return false;

                static bool IsWordChar(char c)
                {
                    if (char.IsLetterOrDigit(c)) return true;
                    if (c == '_') return true;
                    return char.GetUnicodeCategory(c) == UnicodeCategory.ConnectorPunctuation;
                }

                bool leftOk = (index == 0) || !IsWordChar(text[index - 1]);
                int rightPos = index + length;
                bool rightOk = (rightPos >= text.Length) || !IsWordChar(text[rightPos]);
                return leftOk && rightOk;
            }

            private void MarkAsDirty(RichTextBox rtb = null)
            {
                if (rtb != null)
                {
                    SendMessage(rtb.Handle, EM_SETMODIFY, (IntPtr)1, IntPtr.Zero);
                }
                var main0 = this.Owner as MainForm ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
                main0.MarkAsDirty();
            }

            private void SetStatusText(string text = null, bool temporary = false, StatusMode mode = StatusMode.Normal)
            {
                var main = this.Owner as MainForm ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
                main?.SetStatusText(text, temporary, mode);
                Application.DoEvents();
            }

            void ApplyWholeDocumentChange_NotepadStyle(RichTextBox box, string replacementAll, out int savedFirstVisLine)
            {
                savedFirstVisLine = 0;
                if (box is MangoTextBox mtbSnap)
                    savedFirstVisLine = mtbSnap.GetScrollPos();

                IntPtr h = box.Handle;
                SendMessage(h, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                IntPtr oldMask = SendMessage(h, EM_GETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
                SendMessage(h, EM_SETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
                SendMessage(h, EM_STOPGROUPTYPING, IntPtr.Zero, IntPtr.Zero);

                try
                {
                    var all = new CHARRANGE { cpMin = 0, cpMax = -1 };
                    IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<CHARRANGE>());
                    try
                    {
                        Marshal.StructureToPtr(all, p, false);
                        SendMessage(h, EM_EXSETSEL, IntPtr.Zero, p);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(p);
                    }

                    var st = new SETTEXTEX { flags = ST_DEFAULT | ST_KEEPUNDO, codepage = CP_UNICODE };
                    IntPtr stPtr = Marshal.AllocHGlobal(Marshal.SizeOf<SETTEXTEX>());
                    try
                    {
                        Marshal.StructureToPtr(st, stPtr, false);
                        SendMessage(h, EM_SETTEXTEX, stPtr, replacementAll);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(stPtr);
                    }
                }
                finally
                {
                    SendMessage(h, EM_SETEVENTMASK, IntPtr.Zero, oldMask);
                    SendMessage(h, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                    RedrawWindow(h, IntPtr.Zero, IntPtr.Zero,
                        RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW);
                    box.Update();
                    int savedFirstVisLineCopy = savedFirstVisLine;
                    box.BeginInvoke((Action)(() =>
                    {
                        if (box is MangoTextBox mtb)
                        {
                            int now = mtb.GetScrollPos();
                            int delta = savedFirstVisLineCopy - now;
                            if (delta != 0) mtb.SetScrollPos(delta);
                        }
                    }));
                }
            }
        }
    }
}