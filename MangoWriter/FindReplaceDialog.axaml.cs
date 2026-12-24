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
using System.Text;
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
    // Modeless Find & Replace dialog, faithful to MWS's Dialogs.FindReplaceDialog. Find Next mirrors the
    // Find dialog exactly (shared line-wise engine + EditorReveal). Replace replaces the current selection
    // when it is itself a match, then advances; Replace All splices every match in one undoable change.
    // 4a-2.
    public partial class FindReplaceDialog : Window
    {
        private TextEditor _editor = null!;
        private MainWindow _host = null!;

        private readonly TextSearchLinewise _searcher = new TextSearchLinewise();
        private int? _wholeDocOriginIndex;   // stable wrap boundary for Full Document mode
        private SearchMode? _lastWholeMode;  // forward/backward whole-doc cycle; a flip starts a fresh cycle
        private bool _hadHit;                 // chooses the "no more"/"not found" message
        private int _suppressDepth;           // ignore our own selection/text moves
        private bool _busy;                   // one Find (and its modal) at a time
        private RegexHelpDialog? _regexHelp;

        private static readonly IBrush RegexBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE0)); // light yellow

        public FindReplaceDialog()
        {
            InitializeComponent();

            FindNextButton.Click += (_, _) => _ = DoFindAsync(reverse: false);
            ReplaceButton.Click += (_, _) => _ = DoReplaceAsync();
            ReplaceAllButton.Click += (_, _) => DoReplaceAll();
            CancelButton.Click += (_, _) => Close();
            RegexCheck.IsCheckedChanged += (_, _) => ApplyRegexUi();
            RegexHelpButton.Click += (_, _) => OnRegexHelp();
        }

        public void Attach(TextEditor editor, MainWindow host)
        {
            _editor = editor;
            _host = host;
            _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        }

        public string FindText => FindBox.Text ?? string.Empty;
        public bool HasQuery => !string.IsNullOrEmpty(FindBox.Text);

        public void FindNext() => _ = DoFindAsync(reverse: false);
        public void FindPrevious() => _ = DoFindAsync(reverse: true);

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
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) FindPrevious();
                else FindNext();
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
            _searcher.ClearState();
        }

        private void ApplyRegexUi()
        {
            bool rx = RegexCheck.IsChecked == true;
            FindBox.PlaceholderText = rx ? "Enter regular expression..." : string.Empty;
            FindBox.Background = rx ? RegexBrush : null;
            RegexHelpButton.IsEnabled = rx;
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

                string query = FindText;
                if (string.IsNullOrWhiteSpace(query))
                {
                    _host.FindStatus("Enter text to find.", MainWindow.FindSeverity.Warning);
                    return;
                }

                bool wholeWord = WholeWordCheck.IsChecked == true;
                bool matchCase = MatchCaseCheck.IsChecked == true;
                bool isRegex = RegexCheck.IsChecked == true;

                SearchMode mode = ModeFromRadios(DirDown.IsChecked == true, DirUp.IsChecked == true, DirFull.IsChecked == true);
                if (reverse) // Shift+F3 reverses: Full Document → a backward-wrapping mirror (WholeDocumentUp);
                    mode = mode switch // Up/Down just flip to the opposite one-shot direction (no wrap).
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

                // Switching between the forward and backward whole-document cycles starts a fresh cycle.
                if (wholeDoc && mode != _lastWholeMode)
                {
                    _wholeDocOriginIndex = null;
                    _searcher.ClearState();
                }
                _lastWholeMode = wholeDoc ? mode : null;

                int originalStart = wholeDoc
                    ? (_wholeDocOriginIndex ??= start)
                    : start;
                if (!wholeDoc)
                {
                    _wholeDocOriginIndex = null;
                    _searcher.ClearState();
                }

                int bestIdx = -1, bestLen = 0;
                try
                {
                    IEnumerable<(int start, string text)> lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                    if (_searcher.TryFindNextLiteralOrRegex_Linewise(
                            text, lines, query, isRegex, wholeWord, matchCase, mode,
                            start, originalStart, out int idx, out int len))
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
                        _searcher.ClearState();
                    }

                    string msg = !_hadHit
                        ? "Text not found."
                        : mode switch
                        {
                            SearchMode.Up => "No more matches searching up.",
                            SearchMode.Down => "No more matches searching down.",
                            SearchMode.WholeDocument or SearchMode.WholeDocumentUp => "Reached the starting point. No more matches.",
                            _ => "Text not found.",
                        };
                    _host.FindStatus(msg, MainWindow.FindSeverity.Info);
                    await MessageDialog.ShowAsync(this, "Find", msg, "OK");
                    _hadHit = false;
                }
            }
            finally { _busy = false; }
        }

        // Replace: if the current selection is itself a match at its position, replace it and reselect the
        // replacement; then (in both cases) advance to the next match — faithful to MWS's btnReplace_Click.
        private async Task DoReplaceAsync()
        {
            string text = _editor.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                _host.FindStatus("The document is empty.", MainWindow.FindSeverity.Warning);
                return;
            }

            string query = FindText;
            if (string.IsNullOrWhiteSpace(query))
            {
                _host.FindStatus("Enter text to find.", MainWindow.FindSeverity.Warning);
                return;
            }

            bool wholeWord = WholeWordCheck.IsChecked == true;
            bool matchCase = MatchCaseCheck.IsChecked == true;
            bool isRegex = RegexCheck.IsChecked == true;
            SearchMode mode = ModeFromRadios(DirDown.IsChecked == true, DirUp.IsChecked == true, DirFull.IsChecked == true);

            int selStart = _editor.SelectionStart;
            int selLen = _editor.SelectionLength;

            bool selIsMatch = false;
            if (selLen > 0)
            {
                try
                {
                    IEnumerable<(int start, string text)> lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                    if (_searcher.TryFindNextLiteralOrRegex_Linewise(
                            text, lines, query, isRegex, wholeWord, matchCase,
                            SearchMode.Down, selStart, selStart, out int idx, out int len))
                    {
                        _hadHit = true;
                        selIsMatch = (idx == selStart && len == selLen);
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

            if (selIsMatch)
            {
                string repl = ReplaceBox.Text ?? string.Empty;
                _suppressDepth++;
                try
                {
                    _editor.Document.Replace(selStart, selLen, repl);
                    _editor.Select(selStart, repl.Length);
                    _editor.CaretOffset = selStart;
                }
                finally { _suppressDepth--; }

                // Keep the Full-Document wrap origin valid if the replacement shifted text before it.
                if (mode == SearchMode.WholeDocument && _wholeDocOriginIndex is int origin)
                {
                    int delta = repl.Length - selLen;
                    if (delta != 0 && selStart < origin)
                        _wholeDocOriginIndex = origin + delta;
                }
            }

            // Advance to the next match (MWS runs Find Next whether or not it replaced).
            await DoFindAsync(reverse: false);
        }

        // Replace All: collect every match, splice the replacement in, and apply the whole-document change
        // as a single undoable edit — faithful to MWS's btnReplaceAll_Click (EM_SETTEXTEX/ST_KEEPUNDO).
        private void DoReplaceAll()
        {
            string text = _editor.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                _host.FindStatus("The document is empty.", MainWindow.FindSeverity.Warning);
                return;
            }

            string query = FindText;
            if (string.IsNullOrEmpty(query))
            {
                _host.FindStatus("Replaced 0 items.", MainWindow.FindSeverity.Info);
                return;
            }

            bool wholeWord = WholeWordCheck.IsChecked == true;
            bool matchCase = MatchCaseCheck.IsChecked == true;
            bool isRegex = RegexCheck.IsChecked == true;

            List<(int index, int length)> matches;
            try
            {
                IEnumerable<(int start, string text)> lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                matches = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                    text, lines, query, isRegex, wholeWord, matchCase);
            }
            catch (ArgumentException)
            {
                _host.FindStatus("Invalid regular expression.", MainWindow.FindSeverity.Error);
                _ = MessageDialog.ShowAsync(this, "Replace", "Invalid regular expression.", "OK");
                return;
            }
            catch (RegexMatchTimeoutException)
            {
                matches = new List<(int index, int length)>();
            }

            if (matches.Count == 0)
            {
                _host.FindStatus("Replaced 0 items.", MainWindow.FindSeverity.Info);
                return;
            }

            matches.Sort((a, b) => a.index.CompareTo(b.index));
            string repl = ReplaceBox.Text ?? string.Empty;
            int totalCount = matches.Count;

            var sb = new StringBuilder(text.Length);
            int cursor = 0;
            foreach (var (i, len) in matches)
            {
                if (i < cursor) continue; // skip overlaps
                sb.Append(text, cursor, i - cursor);
                sb.Append(repl);
                cursor = i + len;
            }
            sb.Append(text, cursor, text.Length - cursor);
            string newText = sb.ToString();

            var sw = Stopwatch.StartNew();
            _suppressDepth++;
            try
            {
                _editor.Document.Replace(0, _editor.Document.TextLength, newText); // one undo unit
            }
            finally { _suppressDepth--; }
            sw.Stop();

            _wholeDocOriginIndex = null;
            _searcher.ClearState();

            _host.FindStatus(
                $"Replaced {totalCount} item{(totalCount == 1 ? "" : "s")}. In {sw.ElapsedMilliseconds} ms. Press Ctrl+Z to undo.",
                MainWindow.FindSeverity.Success);
        }
    }
}
