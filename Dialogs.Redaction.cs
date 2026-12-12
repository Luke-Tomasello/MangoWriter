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

/*
   *  Redaction — Module Header
   *
   *  What “Redaction” means here
   *  ---------------------------
   *  Redaction is an automated pass over the editor text that locates sensitive tokens
   *  (PII like emails, phones, SSNs, addresses, dates, simple names, etc.) and either:
   *    - Highlights/selects the next hit (single-step), or
   *    - Replaces all hits with a masking form (e.g., U+2588 ▉ blocks) during “Redact All”.
   *
   *  Core roles
   *  ----------
   *  • Dialog (this module): UI surface + orchestration for literals and presets.
   *  • IPresetHitProvider (RedactionPresetManager): supplies PII “presets” and performs
   *    the actual matching given a set of regex patterns.
   *  • Resolvers (per rule): return a PRIORITIZED LIST of regular expressions
   *    (specific → general). Resolvers do not “probe” or match; they only yield patterns.
   *
   *  Key invariants (behavioral contracts)
   *  -------------------------------------
   *  1) Whole-word & case semantics:
   *     - PRESETS: always whole-word AND case-insensitive (independent of UI toggles).
   *       The driver unconditionally adds (?<!\\w)(?:pattern)(?!\\w) and compiles with
   *       RegexOptions.IgnoreCase for non-literal rules.
   *     - LITERAL: respects the “Whole word” and “Match case” checkboxes.
   *
   *  2) Division of responsibility:
   *     - Resolvers: yield regex patterns in priority order; no runtime probing; no options.
   *     - Driver (TryFindNextHit / FindAllHits): compiles patterns with options (case, direction),
   *       applies whole-word guards as per the rule, runs matches, and picks the nearest hit
   *       in the scan direction.
   *
   *  3) Rule priority & tie-breaking:
   *     - Cross-rule order is fixed (PriorityOrder); within a rule, resolver yield order wins.
   *     - Overlaps are de-duplicated in a single pass over the ORIGINAL text:
   *         sort by Start ASC, Priority ASC, Length DESC; on equal spans, presets outrank literals.
   *
   *  4) Safety & performance:
   *     - Replace/Redact All applies replacements in one forward pass with an offset so edits do
   *       not invalidate subsequent indices.
   *     - Regexes use RegexOptions.Compiled | CultureInvariant and a short timeout to avoid
   *       pathological backtracking.
   *     - Right-to-left scans (RegexOptions.RightToLeft) are used for reverse searches.
   *
   *  User-facing notes
   *  -----------------
   *  • Status line: “Presets are always whole-word and case-insensitive. ‘Match case’ and
   *    ‘Whole word’ apply only to literal search.”
   *  • Replace/Redact All preserves scroll position and marks the document as modified.
   *
   *  Extending redaction
   *  -------------------
   *  • To add a new preset:
   *      1) Implement a resolver that yields patterns in specific→general order.
   *      2) Register it in the resolver map with a unique rule id (e.g., "pii.xyz").
   *      3) Add the rule id to PriorityOrder if cross-rule priority matters.
   *  • Resolver guidance:
   *      - Keep patterns small and readable; avoid “kitchen-sink” regexes.
   *      - Prefer non-capturing groups (?:...) unless captures are needed.
   *      - Let the driver handle whole-word, case, direction, and timeouts.
   *
   *  Testing
   *  -------
   *  • Use the “PII Preset Test Doc v1” (Emails / Phones / SSNs / Names / Addresses / Dates /
   *    whole-word “the” / Mixed content) to verify matches and negatives after changes.
   */

using MangoWriter.Search;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using static MangoWriter.MainForm;
using static Utilities.Utilities;

namespace MangoWriter
{
    public static partial class Dialogs
    {
        public partial class RedactionDialog : Form
        {
            private IPresetHitProvider _presetHits;
            public void SetPresetProvider(IPresetHitProvider provider)
            {
                _presetHits = provider;
                _presetHits?.EnableRedaction(true);
            }
            private TextBoxBase TargetTextBox { get; set; }
            private TextBox txtFindWhat;
            public CheckBox chkMatchCase;
            public CheckBox chkWholeWord;
            private CheckBox chkRegularExpression;
            private CheckBox chkSurnames;
            private LinkLabel lnkRegexHelp;
            private LinkLabel lnkSurnameHelp;
            private Button btnFindNext;
            private Button btnRedact;
            private Button btnRedactAll;
            private Button btnCancel;
            private RadioButton radioDown;
            public RadioButton radioUp;
            private GroupBox groupRedactionPresets;
            private CheckBox chkSocialSecurity;
            private CheckBox chkPhoneNumbers;
            private CheckBox chkAddressesUS;
            private CheckBox chkNamesHeuristic;
            private CheckBox chkUrls;
            private CheckBox chkEmailAddresses;
            private CheckBox chkDatesTimes;
            private Label lblFind;
            private Panel pnlInputs;
            private Label lblDirection;
            private RadioButton radioFullDocument;
            private bool _suppressRegexEvents;
            private string _lastRegexText = "";
            private string _lastSurnamesText = "";
            private RegexHelpDialog _regexHelpDlg = null;

            private bool _hadHit = false;
            private TextSearchLinewise _searcher = new TextSearchLinewise();
            public string FindText => txtFindWhat.Text;

            private int? _wholeDocOriginIndex = null;
            internal int? WholeDocOriginIndex
            {
                get => _wholeDocOriginIndex;
                set
                {
#if DEBUG
                    if (_wholeDocOriginIndex != value)
                        System.Diagnostics.Debug.WriteLine(
                            $"[WholeDoc] Origin: {_wholeDocOriginIndex?.ToString() ?? "null"} -> {value?.ToString() ?? "null"}");
#endif
                    _wholeDocOriginIndex = value;
                }
            }
            internal void ResetWholeDocOrigin() => WholeDocOriginIndex = null;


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
            private const uint CP_UNICODE = 1200;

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

            public RedactionDialog(RichTextBox rtb, IPresetHitProvider provider = null)
            {
                TargetTextBox = rtb;
                _presetHits = provider;
                InitializeComponent();
                if (TargetTextBox is RichTextBox)
                    rtb.SelectionChanged += TargetTextBox_SelectionChanged;
                _presetHits?.EnableRedaction(true);
            }

            private void TargetTextBox_SelectionChanged(object sender, EventArgs e)
            {
                Debug.WriteLine("SelectionChanged"); Debug.WriteLine("SelectionChanged");
                if (IsSelectionSuppressed) return;

                // Re-anchor wrap origin to current caret on user moves/clicks
                var rtb = TargetTextBox as RichTextBox;
                if (rtb != null)
                    WholeDocOriginIndex = rtb.SelectionStart;   // <-- key change

                _searcher.ClearState();
                _presetHits?.ClearState();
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
                this.Text = "Redaction Editor";
                this.FormBorderStyle = FormBorderStyle.FixedDialog;
                this.StartPosition = FormStartPosition.CenterParent;
                this.ClientSize = new Size(609, 209);
                this.MaximizeBox = false;
                this.MinimizeBox = false;
                lblFind = new Label
                {
                    Text = "Redact what:",
                    Left = 10,
                    Top = 15,
                    Width = 80,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left
                };
                pnlInputs = new Panel
                {
                    Left = 100,
                    Top = 8,
                    Width = InputsWidth,
                    Height = 40,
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
                pnlInputs.Controls.Add(txtFindWhat);
                chkMatchCase = new CheckBox { Text = "Match case", Left = 100, Top = 45, Anchor = AnchorStyles.Left };
                chkWholeWord = new CheckBox { Text = "Whole word", Left = 220, Top = 45, Anchor = AnchorStyles.Left };
                chkRegularExpression = new CheckBox { Text = "Regular Expression", Left = 100, Top = 65, Width = 125, Anchor = AnchorStyles.Left };
                chkSurnames = new CheckBox { Text = "Surnames", Left = 100, Top = 85, Width = 78, Anchor = AnchorStyles.Left };
                lnkRegexHelp = new LinkLabel
                {
                    Left = 223,
                    Top = 65,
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
                lnkSurnameHelp = new LinkLabel
                {
                    Left = 176,
                    Top = 85,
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
                lblDirection = new Label { Text = "Direction:", Left = 10, Top = 123, Width = 80, Anchor = AnchorStyles.Left };
                radioDown = new RadioButton { Text = "Down", Left = 100, Top = 121, Width = 56, Checked = true, Anchor = AnchorStyles.Left };
                radioUp = new RadioButton { Text = "Up", Left = 100, Top = 143, Anchor = AnchorStyles.Left };
                radioFullDocument = new RadioButton { Text = "Full Document", Left = 180 - 20, Top = 121, Anchor = AnchorStyles.Left };
                btnFindNext = new Button { Text = "Find Next", Left = 10, Top = 174, Width = 80, Anchor = AnchorStyles.Left };
                btnRedact = new Button { Text = "Redact", Left = 100, Top = 174, Width = 80, Anchor = AnchorStyles.Left };
                btnRedactAll = new Button { Text = "Redact All", Left = 190, Top = 174, Width = 80, Anchor = AnchorStyles.Left };
                btnCancel = new Button { Text = "Cancel", Left = 280, Top = 174, Width = 80, Anchor = AnchorStyles.Left };
                groupRedactionPresets = new GroupBox
                {
                    Text = "Redaction Presets",
                    Left = 410,
                    Top = 10,
                    Width = 180,
                    Height = 150,
                    Visible = true
                };
                chkNamesHeuristic = new CheckBox { Visible = false, TabStop = false };
                chkSocialSecurity = new CheckBox { Text = "Social Security Numbers", Left = 10, Top = 20, Width = 160, AutoSize = false };
                chkPhoneNumbers = new CheckBox { Text = "Phone Numbers", Left = 10, Top = 40, Width = 160, AutoSize = false };
                chkAddressesUS = new CheckBox { Text = "Addresses (US)", Left = 10, Top = 60, Width = 160, AutoSize = false };
                chkUrls = new CheckBox { Text = "URLs", Left = 10, Top = 80, Width = 160, AutoSize = false };
                chkEmailAddresses = new CheckBox { Text = "Email Addresses", Left = 10, Top = 100, Width = 160, AutoSize = false };
                chkDatesTimes = new CheckBox { Text = "Dates && Times", Left = 10, Top = 120, Width = 160, AutoSize = false };
                groupRedactionPresets.Controls.AddRange(new Control[]
                {
                    chkSocialSecurity, chkPhoneNumbers, chkAddressesUS, chkUrls,
                    chkEmailAddresses, chkDatesTimes
                });
                this.Controls.AddRange(new Control[]
                {
                    lblFind, pnlInputs,
                    chkMatchCase, chkWholeWord, chkRegularExpression, chkSurnames,
                    lnkRegexHelp, lnkSurnameHelp,
                    lblDirection, radioDown, radioUp, radioFullDocument,
                    btnFindNext, btnRedact, btnRedactAll, btnCancel,
                    groupRedactionPresets
                });
                btnFindNext.Click += btnFindNext_Click;
                btnRedact.Click += btnRedact_Click;
                btnRedactAll.Click += btnRedactAll_Click;
                btnCancel.Click += (s, e) => this.Close();
                chkSocialSecurity.CheckedChanged += chkSocialSecurity_CheckedChanged;
                chkPhoneNumbers.CheckedChanged += chkPhoneNumbers_CheckedChanged;
                chkAddressesUS.CheckedChanged += chkAddressesUS_CheckedChanged;
                chkNamesHeuristic.CheckedChanged += chkNamesHeuristic_CheckedChanged;
                chkUrls.CheckedChanged += (s, e) => _presetHits?.EnableRule("pii.url", chkUrls.Checked);
                chkEmailAddresses.CheckedChanged += chkEmailAddresses_CheckedChanged;
                chkDatesTimes.CheckedChanged += chkDatesTimes_CheckedChanged;
                chkRegularExpression.CheckedChanged += chkRegularExpression_CheckedChanged;
                chkSurnames.CheckedChanged += chkSurnames_CheckedChanged;
                lnkRegexHelp.LinkClicked += LnkRegexHelpLinkClicked;
                lnkSurnameHelp.LinkClicked += LnkSunameHelpLinkClicked;
                this.AcceptButton = btnFindNext;
                this.CancelButton = btnCancel;
            }

            private void chkSocialSecurity_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.ssn", chkSocialSecurity.Checked);
            }

            private void chkPhoneNumbers_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.phone", chkPhoneNumbers.Checked);
            }

            private void chkAddressesUS_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.addr_us", chkAddressesUS.Checked);
            }

            private void chkNamesHeuristic_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.names", chkNamesHeuristic.Checked);
            }

            private void chkEmailAddresses_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.email", chkEmailAddresses.Checked);
            }

            private void chkDatesTimes_CheckedChanged(object sender, EventArgs e)
            {
                _presetHits?.EnableRule("pii.datetime", chkDatesTimes.Checked);
            }

            private void chkRegularExpression_CheckedChanged(object sender, EventArgs e)
            {
                if (_suppressRegexEvents) return;
                _suppressRegexEvents = true;
                if (chkRegularExpression.Checked)
                {
                    _lastSurnamesText = txtFindWhat.Text;
                    chkSurnames.Checked = false;
                    txtFindWhat.Text = _lastRegexText;
                }
                else
                {
                    _lastRegexText = txtFindWhat.Text;
                }
                UpdateRegexUI();
                _suppressRegexEvents = false;
            }

            private void chkSurnames_CheckedChanged(object sender, EventArgs e)
            {
                if (_suppressRegexEvents) return;
                _suppressRegexEvents = true;
                if (chkSurnames.Checked)
                {
                    _lastRegexText = txtFindWhat.Text;
                    chkRegularExpression.Checked = false;
                    txtFindWhat.Text = _lastSurnamesText;
                }
                else
                {
                    _lastSurnamesText = txtFindWhat.Text;
                }
                UpdateRegexUI();
                chkNamesHeuristic.Checked = chkSurnames.Checked;
                _suppressRegexEvents = false;
            }

            private void UpdateRegexUI()
            {
                if (chkRegularExpression.Checked)
                {
                    txtFindWhat.PlaceholderText = "Enter regular expression...";
                    txtFindWhat.BackColor = Color.LightYellow;
                }
                else if (chkSurnames.Checked)
                {
                    txtFindWhat.PlaceholderText = "Tomasello|Liu|Smith";
                    txtFindWhat.BackColor = Color.LightGreen;
                }
                else
                {
                    txtFindWhat.PlaceholderText = string.Empty;
                    txtFindWhat.BackColor = SystemColors.Window;
                }
                lnkRegexHelp.Enabled = chkRegularExpression.Checked;
                lnkSurnameHelp.Enabled = chkSurnames.Checked;
                bool surnamesOn = chkSurnames.Checked;
                chkMatchCase.Enabled = !surnamesOn;
                chkWholeWord.Enabled = !surnamesOn;
                chkMatchCase.TabStop = !surnamesOn;
                chkWholeWord.TabStop = !surnamesOn;
            }

            private void LnkRegexHelpLinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
            {
                _regexHelpDlg?.Close();
                _regexHelpDlg = new RegexHelpDialog(SelectRtf.RegEx_Redaction);
                _regexHelpDlg.Show(this);
            }

            private void LnkSunameHelpLinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
            {
                _regexHelpDlg?.Close();
                _regexHelpDlg = new RegexHelpDialog(SelectRtf.RegEx_Surname);
                _regexHelpDlg.Show(this);
            }

            private void btnFindNext_Click(object sender, EventArgs e)
            {
                using var _ = SuppressSelection();

                // BG1: enter
                Debug.WriteLine("BG1:ENTER btnFindNext_Click");

                switch (CheckWorkReady(out string error))
                {
                    case WorkReady.OK:
                        SetStatusText(null);
                        Debug.WriteLine("BG1:WorkReady=OK");
                        break;
                    case WorkReady.NoDocument:
                        Debug.WriteLine("BG1:WorkReady=NoDocument");
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        Debug.WriteLine("BG1:WorkReady=NothingToDo");
                        SetStatusText("Enter text to find or enable at least one preset rule.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.InvalidSurnames:
                        Debug.WriteLine($"BG1:WorkReady=InvalidSurnames err='{error}'");
                        SetStatusText(error, temporary: false, StatusMode.Error);
                        PlayMessageBoxBeep(MessageBoxIcon.Warning);
                        txtFindWhat.Focus();
                        txtFindWhat.SelectAll();
                        return;
                }

                SyncLiteralForCurrentContext();
                string text = TargetTextBox.Text;
                string literal_text = txtFindWhat.Text;
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isSurnames = chkSurnames.Checked;
                bool isRegex = chkRegularExpression.Checked;
                var mode = GetModeFromOptions(
                    down: radioDown.Checked,
                    up: radioUp.Checked,
                    wholeDocument: radioFullDocument.Checked);
                bool forward = (mode != SearchMode.Up);

                int selStart = TargetTextBox.SelectionStart;
                int selLen = TargetTextBox.SelectionLength;

                int start = forward
                    ? selStart + selLen
                    : selStart;

                int originalStart = (mode == SearchMode.WholeDocument)
                    ? (WholeDocOriginIndex ??= start)
                    : start;

                Debug.WriteLine($"BG1:MODE mode={mode} forward={forward} wholeDoc={(mode == SearchMode.WholeDocument)}");
                Debug.WriteLine($"BG1:SELECTION selStart={selStart} selLen={selLen}");
                Debug.WriteLine($"BG1:ORIGIN start={start} origin={(WholeDocOriginIndex?.ToString() ?? "null")} originalStart={originalStart}");

                if (mode != SearchMode.WholeDocument)
                {
                    Debug.WriteLine("BG1:RESET non-whole-doc: resetting origin and finder state");
                    ResetWholeDocOrigin();
                    _searcher.ClearState();
                    _presetHits?.ClearState();
                }

                if (isSurnames)
                {
                    var tokens = ParseSurnamesFromInput(literal_text);
                    Debug.WriteLine($"BG1:SURNAMES enabled count={tokens.Count}");
                    if (tokens.Count > 0) _presetHits?.SetSurnames(tokens);
                    else _presetHits?.ClearSurnames();
                }
                else
                {
                    _presetHits?.ClearSurnames();
                    Debug.WriteLine("BG1:SURNAMES disabled");
                }

                bool hasLiteral = !string.IsNullOrEmpty(literal_text);
                bool usePresets = _presetHits?.HasAnyPresetRuleEnabled == true;
                Debug.WriteLine($"BG1:PATH hasLiteral={hasLiteral} isRegex={isRegex} wholeWord={wholeWord} matchCase={matchCase} usePresets={usePresets}");

                int bestIdx = -1, bestLen = 0;

                if (hasLiteral && !isSurnames)
                {
                    try
                    {
                        var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                        Debug.WriteLine($"BG1:CALL literal TryFind next: start={start} originalStart={originalStart} lines={lines.Count()}");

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
                            Debug.WriteLine($"BG1:RET literal HIT idx={idx} len={len}");
                        }
                        else
                        {
                            Debug.WriteLine("BG1:RET literal MISS");
                        }
                    }
                    catch (ArgumentException)
                    {
                        Debug.WriteLine("BG1:EXC Invalid regex");
                        SetStatusText("Invalid regular expression.", temporary: true, StatusMode.Error);
                        MessageBox.Show("Invalid regular expression.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        Debug.WriteLine("BG1:EXC Regex timeout in FindNext");
                    }
                }

                if (usePresets && _presetHits != null)
                {
                    Debug.WriteLine($"BG1:CALL presets TryFind: from={start} originalStart={originalStart}");
                    if (_presetHits.TryFindNextHit(
                            text: text,
                            from: start,
                            mode: mode,
                            originalStart: originalStart,
                            matchCase: matchCase,
                            wholeWord: wholeWord,
                            out int pIdx,
                            out int pLen))
                    {
                        Debug.WriteLine($"BG1:RET presets HIT pIdx={pIdx} pLen={pLen}");
                        _hadHit = true;

                        if (bestIdx == -1)
                        {
                            bestIdx = pIdx;
                            bestLen = pLen;
                            Debug.WriteLine("BG1:CHOOSE presets (only hit)");
                        }
                        else
                        {
                            if (mode == SearchMode.Up)
                            {
                                int bestEnd = bestIdx + bestLen;
                                int pEnd = pIdx + pLen;
                                bool take = (pEnd > bestEnd) || (pEnd == bestEnd && pLen > bestLen);
                                Debug.WriteLine($"BG1:TIE up compare bestEnd={bestEnd} pEnd={pEnd} take={take}");
                                if (take) { bestIdx = pIdx; bestLen = pLen; Debug.WriteLine("BG1:CHOOSE presets (up)"); }
                            }
                            else
                            {
                                bool take = (pIdx < bestIdx) || (pIdx == bestIdx && pLen > bestLen);
                                Debug.WriteLine($"BG1:TIE down compare bestIdx={bestIdx} pIdx={pIdx} take={take}");
                                if (take) { bestIdx = pIdx; bestLen = pLen; Debug.WriteLine("BG1:CHOOSE presets (down)"); }
                            }
                        }
                    }
                    else
                    {
                        Debug.WriteLine("BG1:RET presets MISS");
                    }
                }

                if (bestIdx != -1)
                {
                    Debug.WriteLine($"BG1:APPLY selection idx={bestIdx} len={bestLen}");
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
                        Debug.WriteLine($"BG1:VIS selVisible={isVisible} p0=({p0.X},{p0.Y}) p1=({p1.X},{p1.Y})");
                        if (!isVisible) rtb.ScrollToCaret();
                    }
                    TargetTextBox.Focus();
                    Debug.WriteLine("BG1:EXIT hit");
                }
                else
                {
                    if (mode == SearchMode.WholeDocument)
                    {
                        Debug.WriteLine("BG1:END whole-doc miss → resetting origin & states");
                        ResetWholeDocOrigin();
                        _searcher.ClearState();
                        _presetHits?.ClearState();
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
                    Debug.WriteLine($"BG1:EXIT miss msg='{msg}' hadHit={_hadHit}");
                    SetStatusText(msg, temporary: true, StatusMode.Information);
                    MessageBox.Show(msg, "Find", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _hadHit = false;
                }
            }

            private void btnRedact_Click(object sender, EventArgs e)
            {
                using var _ = SuppressSelection();

                switch (CheckWorkReady(out string error))
                {
                    case WorkReady.OK:
                        // since CheckWorkReady can generate persistant messages, we clear on a good result.
                        SetStatusText(null);
                        break;
                    case WorkReady.NoDocument:
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find or enable at least one preset rule.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.InvalidSurnames:
                        SetStatusText(error, temporary: false, StatusMode.Error);
                        PlayMessageBoxBeep(MessageBoxIcon.Warning);
                        txtFindWhat.Focus();
                        txtFindWhat.SelectAll();
                        return;
                }

                SyncLiteralForCurrentContext();

                var rtb = TargetTextBox;
                string text = rtb.Text;
                string literal_text = txtFindWhat.Text;
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isSurnames = chkSurnames.Checked;
                bool isRegex = chkRegularExpression.Checked;

                var mode = GetModeFromOptions(
                    down: radioDown.Checked,
                    up: radioUp.Checked,
                    wholeDocument: radioFullDocument.Checked);

                bool forward = (mode != SearchMode.Up);
                int start = forward
                    ? rtb.SelectionStart + rtb.SelectionLength
                    : rtb.SelectionStart;

                // Delegate wrap boundary/state to Find-Next: establish or clear origin/state here only.
                if (mode == SearchMode.WholeDocument)
                {
                    // Establish stable boundary for this redaction session (if not set yet)
                    WholeDocOriginIndex ??= start;
                }
                else
                {
                    // Not a whole-doc session: clear any lingering origin and per-engine state
                    ResetWholeDocOrigin();
                    _searcher.ClearState();
                    _presetHits?.ClearState();
                }

                // Surnames resolver setup (no-op when not enabled)
                if (isSurnames)
                {
                    var tokens = ParseSurnamesFromInput(literal_text);
                    if (tokens.Count > 0) _presetHits?.SetSurnames(tokens);
                    else _presetHits?.ClearSurnames();
                }
                else
                {
                    _presetHits?.ClearSurnames();
                }

                bool hasLiteral = !string.IsNullOrEmpty(literal_text);
                bool usePresets = _presetHits?.HasAnyPresetRuleEnabled == true;

                // Evaluate current selection
                int selStart = rtb.SelectionStart;
                int selLen = rtb.SelectionLength;
                string selected = rtb.SelectedText;

                // Does current selection equal the literal hit exactly?
                bool selIsLiteral = false;
                if (!isSurnames && hasLiteral && selLen > 0)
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
                                mode: SearchMode.Down,     // exact-at-selection check (no wrap)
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
                        // treat as non-match; continue
                    }
                }

                // Does current selection equal a preset hit exactly?
                bool selIsPreset = false;
                if (usePresets && selLen > 0 && _presetHits != null)
                {
                    if (_presetHits.TryFindNextHit(
                            text: text,
                            from: selStart,
                            mode: SearchMode.Down,        // exact-at-selection check (no wrap)
                            originalStart: selStart,
                            matchCase: matchCase,
                            wholeWord: wholeWord,
                            out int pIdx, out int pLen))
                    {
                        _hadHit = true;
                        selIsPreset = (pIdx == selStart && pLen == selLen);
                    }
                }

                if (selIsLiteral || selIsPreset)
                {
                    // Redact in-place
                    int newLen;
                    using var dummy = MainForm.CreateMeasureRtb(rtb);
                    string masked = MainForm.MaskUsingDummy(dummy, selected, '\u2588');
                    rtb.SelectedText = masked;
                    newLen = masked.Length;
                    rtb.Select(selStart, newLen);

                    _presetHits?.UpdateSessionSpans(selStart, selLen, rtb.Text);

                    // Maintain Whole-Document origin stability if the edit occurred before the origin
                    if (mode == SearchMode.WholeDocument && WholeDocOriginIndex is int origin)
                    {
                        int delta = newLen - selLen;
                        if (delta != 0 && selStart < origin)
                            WholeDocOriginIndex = origin + delta;
                    }

                    // Advance to the next match (Find Next owns wrap/stop semantics)
                    btnFindNext.PerformClick();
                }
                else
                {
                    // No match at selection—advance first, then redact if needed
                    btnFindNext.PerformClick();
                }
            }

            private void btnRedactAll_Click(object sender, EventArgs e)
            {
                switch (CheckWorkReady(out string error))
                {
                    case WorkReady.OK:
                        // since CheckWorkReady can generate persistant messages, we clear on a good result.
                        SetStatusText(null);
                        break;
                    case WorkReady.NoDocument:
                        SetStatusText("The Document is empty.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.NothingToDo:
                        SetStatusText("Enter text to find or enable at least one preset rule.", temporary: true, StatusMode.Warning);
                        return;
                    case WorkReady.InvalidSurnames:
                        SetStatusText(error, temporary: false, StatusMode.Error);
                        PlayMessageBoxBeep(MessageBoxIcon.Warning);
                        txtFindWhat.Focus();
                        txtFindWhat.SelectAll();
                        return;
                }

                SyncLiteralForCurrentContext();
                var rtb = TargetTextBox as RichTextBox;
                if (rtb == null) return;
                string text = rtb.Text;
                string literal_text = txtFindWhat.Text;
                bool matchCase = chkMatchCase.Checked;
                bool wholeWord = chkWholeWord.Checked;
                bool isSurnames = chkSurnames.Checked;
                bool isRegex = chkRegularExpression.Checked;

                if (isSurnames)
                {
                    if (string.IsNullOrWhiteSpace(literal_text))
                    {
                        _presetHits?.ClearSurnames();
                    }
                    else
                    {
                        try
                        {
                            string _validatePattern = BuildEffectiveLiteral(literal_text, true);
                            _ = new Regex(_validatePattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
                            var tokens = literal_text.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0);
                            _presetHits?.SetSurnames(tokens);
                        }
                        catch (ArgumentException)
                        {
                            MessageBox.Show("Invalid regular expression.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                    }
                }
                else
                {
                    _presetHits?.ClearSurnames();
                }

                if (_presetHits == null || !_presetHits.HasAnyRuleEnabled)
                {
                    SetStatusText("Nothing to redact — enable a preset or enter a literal.", temporary: true, StatusMode.Warning);
                    return;
                }

                string newText;
                int firstVisibleLine = 0;
                SetStatusText("Redacting...", temporary: false, StatusMode.Information);
                var sw = Stopwatch.StartNew();
                var hits = _presetHits.FindAllHits(text, matchCase, wholeWord, rtb, out newText);
                if (hits.Count == 0)
                {
                    SetStatusText("Redacted 0 items.", temporary: true, StatusMode.Information);
                    return;
                }

                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var (_, _, hitRuleId) in hits)
                {
                    counts.TryGetValue(hitRuleId, out var c);
                    counts[hitRuleId] = c + 1;
                }

                int totalCount = hits.Count;
                string Summary(Dictionary<string, int> map)
                {
                    var parts = new List<string>(map.Count);
                    var nameCount = 0;
                    foreach (var kv in map)
                    {
                        if (kv.Key == "pii.names.learned" || kv.Key == "pii.names")
                        {
                            nameCount += kv.Value;
                            continue;
                        }
                        if (kv.Value > 0)
                        {
                            string name = _presetHits.GetFriendlyName(kv.Key);
                            parts.Add($"{name} ({kv.Value})");
                        }
                    }
                    if (nameCount > 0)
                        parts.Add($"{_presetHits.GetFriendlyName("pii.names")} ({nameCount})");
                    return string.Join(", ", parts);
                }

                string DebugSummary(Dictionary<string, int> map)
                {
                    var parts = new List<string>(map.Count);
                    foreach (var kv in map)
                    {
                        string name = _presetHits.GetFriendlyName(kv.Key);
                        parts.Add($"{name} ({kv.Value})");
                    }
                    return string.Join(", ", parts);
                }

                ApplyWholeDocumentChange_NotepadStyle(rtb, newText, out firstVisibleLine);
                MarkAsDirty(rtb);
                sw.Stop();
                var ms = sw.ElapsedMilliseconds;
                SetStatusText($"Redacted {totalCount} item{(totalCount == 1 ? "" : "s")}. " +
                              $"Targets: {Summary(counts)}. In {ms} ms. Press Ctrl+Z to undo.",
                              temporary: true, StatusMode.Success);
                Debug.WriteLine($"Redacted {totalCount} item{(totalCount == 1 ? "" : "s")}. " +
                                $"Targets: {DebugSummary(counts)}. In {ms} ms.");
                _presetHits.UpdateSessionSpans(0, 0, rtb.Text);
                MarkAsDirty();
            }

            #region Suppression Management
            private int _suppressSelDepth;
            private bool IsSelectionSuppressed => _suppressSelDepth > 0;
            private IDisposable SuppressSelection() => new SelectionSuppressionScope(this);

            private sealed class SelectionSuppressionScope : IDisposable
            {
                private readonly RedactionDialog _owner;
                private bool _disposed;

                public SelectionSuppressionScope(RedactionDialog owner)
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
                NothingToDo,
                InvalidSurnames
            }

            private WorkReady CheckWorkReady(out string error, bool treatWhitespaceDocAsEmpty = true)
            {
                error = string.Empty;

                if (TargetTextBox == null || TargetTextBox.TextLength == 0)
                    return WorkReady.NoDocument;

                if (treatWhitespaceDocAsEmpty && string.IsNullOrWhiteSpace(TargetTextBox.Text))
                    return WorkReady.NoDocument;

                bool hasLiteral = !string.IsNullOrWhiteSpace(txtFindWhat.Text);
                bool hasPresets = _presetHits?.HasAnyRuleEnabled == true;

                // If the UI has a surnames toggle, validate when it's ON.
                if ((chkSurnames?.Checked ?? false))
                {
                    if (!TryGetCleanSurnameTokens(txtFindWhat.Text, out var tokens, out var err))
                    {
                        error = err;
                        return WorkReady.InvalidSurnames;
                    }

                    // If user checked surnames but after cleaning there are no tokens,
                    // we only proceed if some other preset is enabled.
                    if (tokens.Count == 0 && !hasLiteral && !hasPresets)
                        return WorkReady.NothingToDo;
                }

                return (hasLiteral || hasPresets) ? WorkReady.OK : WorkReady.NothingToDo;
            }

            public static void PlayMessageBoxBeep(MessageBoxIcon icon)
            {
                switch (icon)
                {
                    case MessageBoxIcon.Error: SystemSounds.Hand.Play(); break;
                    case MessageBoxIcon.Warning: SystemSounds.Exclamation.Play(); break;
                    case MessageBoxIcon.Information: SystemSounds.Asterisk.Play(); break;
                    case MessageBoxIcon.Question: SystemSounds.Question.Play(); break;
                    default: SystemSounds.Beep.Play(); break; // MB_OK / no icon
                }
            }

            // Letters-only chunks (Unicode), with optional inner apostrophes/hyphens/dashes.
            // No digits, no other punctuation. At least 2 letters per chunk.
            private static readonly Regex _surnameTokenRx = new Regex(
                @"^\p{L}{2,}(?:['\u2019\u2018\u02BC\u2032\u00B4\u002D\u2010\u2011\u2012\u2013\u2014\u2015]\p{L}{2,})*$",
                RegexOptions.CultureInvariant | RegexOptions.Compiled);

            /// <summary>
            /// Validates and normalizes the surnames input into tokens.
            /// - Expected form: nameword|nameword|...
            /// - Strips ALL whitespace (inside and around tokens).
            /// - Ignores empty tokens (e.g., trailing or duplicate '|').
            /// Returns false and an error message if any token is invalid.
            /// </summary>
            private bool TryGetCleanSurnameTokens(string input, out List<string> tokens, out string error)
            {
                tokens = new List<string>();
                error = string.Empty;

                if (string.IsNullOrWhiteSpace(input))
                    return true; // empty is allowed; caller may ClearSurnames()

                foreach (var raw in input.Split('|'))
                {
                    var t = raw;
                    if (t == null) continue;

                    // Strip ALL whitespace (accept “intra spaces” but remove them)
                    t = Regex.Replace(t, @"\s+", "");
                    if (t.Length == 0) continue; // ignore empties

                    if (!_surnameTokenRx.IsMatch(t))
                    {
                        error = $"Invalid surname token: “{raw.Trim()}”. " +
                                "Only letters, apostrophes (’ '), and hyphens/dashes are allowed, " +
                                "with at least two letters per part.";
                        return false;
                    }

                    tokens.Add(t);
                }

                return true;
            }

            private void SyncLiteralForCurrentContext()
            {
                if (_presetHits == null) return;
                bool isSurnames = chkSurnames.Checked;
                bool hasLiteral = !string.IsNullOrEmpty(txtFindWhat.Text);
                bool wholeWord = chkWholeWord.Checked;
                bool matchCase = chkMatchCase.Checked;
                bool isRegex = chkRegularExpression.Checked;
                if (isSurnames || !hasLiteral)
                {
                    _presetHits.SetLiteral(null, false, false, false);
                    return;
                }
                _presetHits.SetLiteral(txtFindWhat.Text, matchCase, wholeWord, isRegex);
            }

            private static List<string> ParseSurnamesFromInput(string input)
            {
                if (string.IsNullOrWhiteSpace(input)) return new List<string>(0);
                return input
                    .Split('|')
                    .Select(s => s.Trim())
                    .Where(s => s.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            private static string BuildEffectiveLiteral(string userInput, bool surnamesMode)
            {
                if (!surnamesMode) return userInput ?? string.Empty;
                if (string.IsNullOrWhiteSpace(userInput)) return string.Empty;
                var parts = userInput.Split('|')
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Select(Regex.Escape)
                    .ToArray();
                if (parts.Length == 0) return string.Empty;
                string surnamesAlt = string.Join("|", parts);
                return $@"\b(?-i:[A-Z][a-z]+)(?:\s+(?-i:(?:[A-Z]\.|[A-Z][a-z]+)))?\s+(?i:(?:{surnamesAlt}))\b";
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