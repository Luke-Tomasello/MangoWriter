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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using MangoWriter.Search;

namespace MangoWriter
{
    // Modeless bulk-redaction dialog, faithful to MWS's RedactionDialog. It drives the Core
    // RedactionPresetManager (preset PII rules + a literal/regex query) to locate hits, then masks them
    // with RedactionMask (grapheme-safe █). Find Next mirrors the Find dialog (select + reveal); Redact
    // masks the current selection when it is exactly a hit, then advances; Redact All masks every hit in
    // one undoable change. Surnames/names are deferred to a later slice, so that checkbox is not shown.
    // 4d (Slice B).
    public partial class RedactDialog : Window
    {
        private TextEditor _editor = null!;
        private MainWindow _host = null!;

        private readonly RedactionPresetManager _manager = new RedactionPresetManager();
        private int? _wholeDocOriginIndex;   // stable wrap boundary for Full Document mode
        private SearchMode? _lastWholeMode;   // forward/backward whole-doc cycle; a flip starts a fresh cycle
        private bool _hadHit;                 // chooses the "no more"/"not found" message
        private int _suppressDepth;           // ignore our own selection/text moves
        private bool _busy;                   // one Find (and its modal) at a time
        private RegexHelpDialog? _regexHelp;

        private static readonly IBrush RegexBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE0)); // light yellow
        private static readonly IBrush SurnameBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xFF, 0xE0)); // light green

        public RedactDialog()
        {
            InitializeComponent();

            FindNextButton.Click += (_, _) => _ = DoFindAsync(reverse: false);
            RedactButton.Click += (_, _) => _ = DoRedactAsync();
            RedactAllButton.Click += (_, _) => DoRedactAll();
            CancelButton.Click += (_, _) => Close();
            RegexCheck.IsCheckedChanged += (_, _) => ApplyRegexUi();
            SurnamesCheck.IsCheckedChanged += (_, _) => ApplySurnamesUi();
            RegexHelpButton.Click += (_, _) => OnRegexHelp();
        }

        public void Attach(TextEditor editor, MainWindow host)
        {
            _editor = editor;
            _host = host;
            _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        }

        public void FocusInput()
        {
            FindBox.Focus();
            FindBox.SelectAll();
        }

        protected override void OnClosed(EventArgs e)
        {
            _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
            _regexHelp?.Close();
            base.OnClosed(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.F3)
            {
                _ = DoFindAsync(reverse: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private void OnCaretMoved(object? sender, EventArgs e)
        {
            if (_suppressDepth > 0) return;
            _wholeDocOriginIndex = null;
            _lastWholeMode = null;
            _manager.ClearState();
        }

        private void ApplyRegexUi()
        {
            bool sur = SurnamesCheck.IsChecked == true;
            bool rx = RegexCheck.IsChecked == true && !sur; // in surname mode the box is a name list, not a regex
            // Highlight the box to signal its mode: green for a surname list, yellow for a regex. The
            // placeholder is just an example — the pipe format reads itself.
            FindBox.Background = sur ? SurnameBrush : rx ? RegexBrush : null;
            RegexHelpButton.IsEnabled = rx;
            FindBox.PlaceholderText = sur
                ? "barrett|hamilton|hu|pruitt|lin"
                : rx ? "Enter regular expression..." : string.Empty;
        }

        private void ApplySurnamesUi()
        {
            // While Surnames is on, "Redact what" holds a pipe-separated surname list — regex is meaningless,
            // so disable it (and refresh the box hint/highlight).
            RegexCheck.IsEnabled = SurnamesCheck.IsChecked != true;
            ApplyRegexUi();
        }

        private void OnRegexHelp()
        {
            _regexHelp?.Close();
            _regexHelp = new RegexHelpDialog();
            _regexHelp.Closed += (_, _) => _regexHelp = null;
            _regexHelp.Show(this);
        }

        private static SearchMode ModeFromRadios(bool down, bool up, bool full)
            => full ? SearchMode.WholeDocument : up ? SearchMode.Up : SearchMode.Down;

        // Push the current UI state into the engine: enable the master switch, each checked preset rule,
        // and the literal/regex query. The names/surname rule stays disabled (its own slice).
        private void SyncManager()
        {
            _manager.EnableRedaction(true);
            _manager.EnableRule("pii.ssn", PresetSsn.IsChecked == true);
            _manager.EnableRule("pii.phone", PresetPhone.IsChecked == true);
            _manager.EnableRule("pii.addr_us", PresetAddr.IsChecked == true);
            _manager.EnableRule("pii.url", PresetUrl.IsChecked == true);
            _manager.EnableRule("pii.email", PresetEmail.IsChecked == true);
            _manager.EnableRule("pii.datetime", PresetDate.IsChecked == true);

            if (SurnamesCheck.IsChecked == true)
            {
                // Surname mode: the "Redact what" box is a pipe-separated surname list (not a literal query).
                // Enable the names rule and feed it the list; clear the literal so the pipes aren't searched.
                _manager.EnableRule("pii.names", true);
                _manager.SetSurnames(ParseSurnames(FindBox.Text));
                _manager.SetLiteral(string.Empty, false, false, false);
            }
            else
            {
                _manager.EnableRule("pii.names", false);
                _manager.ClearSurnames();
                _manager.SetLiteral(FindBox.Text ?? string.Empty,
                    MatchCaseCheck.IsChecked == true, WholeWordCheck.IsChecked == true, RegexCheck.IsChecked == true);
            }
        }

        private static IEnumerable<string> ParseSurnames(string? text)
            => (text ?? string.Empty).Split('|').Select(s => s.Trim()).Where(s => s.Length > 0);

        private async Task DoFindAsync(bool reverse)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                string text = _editor.Text ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    _host.FindStatus("The document is empty.", MainWindow.FindSeverity.Warning);
                    return;
                }

                SyncManager();
                if (!_manager.HasAnyRuleEnabled)
                {
                    _host.FindStatus("Enter text to redact or enable at least one preset.", MainWindow.FindSeverity.Warning);
                    return;
                }

                bool wholeWord = WholeWordCheck.IsChecked == true;
                bool matchCase = MatchCaseCheck.IsChecked == true;

                SearchMode mode = ModeFromRadios(DirDown.IsChecked == true, DirUp.IsChecked == true, DirFull.IsChecked == true);
                if (reverse) // Shift+F3 reverses: Full Document → backward-wrapping mirror; Up/Down just flip.
                    mode = mode switch
                    {
                        SearchMode.WholeDocument => SearchMode.WholeDocumentUp,
                        SearchMode.Up => SearchMode.Down,
                        _ => SearchMode.Up,
                    };

                bool wholeDoc = mode is SearchMode.WholeDocument or SearchMode.WholeDocumentUp;
                bool forward = mode != SearchMode.Up && mode != SearchMode.WholeDocumentUp;
                int selStart = _editor.SelectionStart;
                int selLen = _editor.SelectionLength;
                int start = forward ? selStart + selLen : selStart;

                if (wholeDoc && mode != _lastWholeMode)
                {
                    _wholeDocOriginIndex = null;
                    _manager.ClearState();
                }
                _lastWholeMode = wholeDoc ? mode : null;

                int originalStart = wholeDoc ? (_wholeDocOriginIndex ??= start) : start;
                if (!wholeDoc)
                {
                    _wholeDocOriginIndex = null;
                    _manager.ClearState();
                }

                int bestIdx = -1, bestLen = 0;
                try
                {
                    if (_manager.TryFindNextHit(text, start, mode, originalStart, matchCase, wholeWord,
                            out int idx, out int len, out _))
                    {
                        _hadHit = true;
                        bestIdx = idx;
                        bestLen = len;
                    }
                }
                catch (ArgumentException)
                {
                    _host.FindStatus("Invalid regular expression.", MainWindow.FindSeverity.Error);
                    await MessageDialog.ShowAsync(this, "Error", "Invalid regular expression.", "OK");
                    return;
                }
                catch (RegexMatchTimeoutException)
                {
                    return;
                }

                if (bestIdx != -1)
                {
                    _suppressDepth++;
                    try
                    {
                        _editor.Select(bestIdx, bestLen);
                        _editor.CaretOffset = bestIdx;
                    }
                    finally { _suppressDepth--; }

                    int revealIdx = bestIdx, revealLen = bestLen;
                    Dispatcher.UIThread.Post(() => EditorReveal.RevealMatch(_editor, revealIdx, revealLen), DispatcherPriority.Background);
                    _editor.Focus();
                }
                else
                {
                    if (wholeDoc)
                    {
                        _wholeDocOriginIndex = null;
                        _lastWholeMode = null;
                        _manager.ClearState();
                    }

                    string msg = !_hadHit
                        ? "No matches found."
                        : mode switch
                        {
                            SearchMode.Up => "No more matches searching up.",
                            SearchMode.Down => "No more matches searching down.",
                            SearchMode.WholeDocument or SearchMode.WholeDocumentUp => "Reached the starting point. No more matches.",
                            _ => "No matches found.",
                        };
                    _host.FindStatus(msg, MainWindow.FindSeverity.Info);
                    await MessageDialog.ShowAsync(this, "Redaction", msg, "OK");
                    _hadHit = false;
                }
            }
            finally { _busy = false; }
        }

        // Redact: if the current selection is itself a hit at its position, mask it and reselect the mask;
        // then (in both cases) advance to the next hit — faithful to MWS's btnRedact_Click.
        private async Task DoRedactAsync()
        {
            string text = _editor.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                _host.FindStatus("The document is empty.", MainWindow.FindSeverity.Warning);
                return;
            }

            SyncManager();
            if (!_manager.HasAnyRuleEnabled)
            {
                _host.FindStatus("Enter text to redact or enable at least one preset.", MainWindow.FindSeverity.Warning);
                return;
            }

            bool wholeWord = WholeWordCheck.IsChecked == true;
            bool matchCase = MatchCaseCheck.IsChecked == true;

            int selStart = _editor.SelectionStart;
            int selLen = _editor.SelectionLength;

            bool selIsHit = false;
            if (selLen > 0)
            {
                try
                {
                    if (_manager.TryFindNextHit(text, selStart, SearchMode.Down, selStart, matchCase, wholeWord,
                            out int idx, out int len, out _))
                    {
                        _hadHit = true;
                        selIsHit = (idx == selStart && len == selLen);
                    }
                }
                catch (ArgumentException)
                {
                    _host.FindStatus("Invalid regular expression.", MainWindow.FindSeverity.Error);
                    await MessageDialog.ShowAsync(this, "Error", "Invalid regular expression.", "OK");
                    return;
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }

            if (selIsHit)
            {
                string masked = RedactionMask.Mask(_editor.Document.GetText(selStart, selLen));
                _suppressDepth++;
                try
                {
                    _editor.Document.Replace(selStart, selLen, masked);
                    _editor.Select(selStart, masked.Length);
                    _editor.CaretOffset = selStart;
                }
                finally { _suppressDepth--; }

                // Keep the Full-Document wrap origin valid if the mask changed length before it.
                if (_wholeDocOriginIndex is int origin)
                {
                    int delta = masked.Length - selLen;
                    if (delta != 0 && selStart < origin)
                        _wholeDocOriginIndex = origin + delta;
                }
            }

            await DoFindAsync(reverse: false);
        }

        // Redact All: collect every hit, mask each span, and apply the whole-document change as a single
        // undoable edit — faithful to MWS's btnRedactAll_Click.
        private void DoRedactAll()
        {
            string text = _editor.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                _host.FindStatus("The document is empty.", MainWindow.FindSeverity.Warning);
                return;
            }

            SyncManager();
            if (!_manager.HasAnyRuleEnabled)
            {
                _host.FindStatus("Enter text to redact or enable at least one preset.", MainWindow.FindSeverity.Warning);
                return;
            }

            bool wholeWord = WholeWordCheck.IsChecked == true;
            bool matchCase = MatchCaseCheck.IsChecked == true;

            List<(int index, int length, string ruleId)> hits;
            try
            {
                hits = _manager.FindAllHits(text, matchCase, wholeWord);
            }
            catch (ArgumentException)
            {
                _host.FindStatus("Invalid regular expression.", MainWindow.FindSeverity.Error);
                _ = MessageDialog.ShowAsync(this, "Redaction", "Invalid regular expression.", "OK");
                return;
            }
            catch (RegexMatchTimeoutException)
            {
                hits = new List<(int index, int length, string ruleId)>();
            }

            if (hits.Count == 0)
            {
                _host.FindStatus("Redacted 0 items.", MainWindow.FindSeverity.Info);
                return;
            }

            var spans = hits.Select(h => (h.index, h.length)).ToList();
            string newText = RedactionMask.ApplyAll(text, spans);

            var sw = Stopwatch.StartNew();
            _suppressDepth++;
            try
            {
                _editor.Document.Replace(0, _editor.Document.TextLength, newText); // one undo unit
            }
            finally { _suppressDepth--; }
            sw.Stop();

            _wholeDocOriginIndex = null;
            _manager.ClearState();

            int total = hits.Count;
            _host.FindStatus(
                $"Redacted {total} item{(total == 1 ? "" : "s")}. Targets: {Summary(hits)}. In {sw.ElapsedMilliseconds} ms. Press Ctrl+Z to undo.",
                MainWindow.FindSeverity.Success);
        }

        // Per-type counts for the status line, e.g. "SSN (2), Email Address (5)".
        private string Summary(List<(int index, int length, string ruleId)> hits)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, _, ruleId) in hits)
            {
                counts.TryGetValue(ruleId, out int c);
                counts[ruleId] = c + 1;
            }
            return string.Join(", ", counts.Select(kv => $"{_manager.GetFriendlyName(kv.Key)} ({kv.Value})"));
        }
    }
}
