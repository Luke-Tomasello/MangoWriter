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
    // Modeless Find dialog, faithful to MWS's Dialogs.FindDialog. Drives the shared line-wise engine
    // (MangoWriter.Search.TextSearchLinewise, already in Core) against the AvaloniaEdit document, so
    // regex/whole-word/case/direction behavior is identical to MWS. Find only; Replace lives in
    // FindReplaceDialog. The regex "?" opens the shared RegexHelpDialog.
    public partial class FindDialog : Window
    {
        private TextEditor _editor = null!;
        private MainWindow _host = null!;

        private readonly TextSearchLinewise _searcher = new TextSearchLinewise();
        private int? _wholeDocOriginIndex;   // stable wrap boundary for Full Document mode
        private SearchMode? _lastWholeMode;  // forward/backward whole-doc cycle; a flip starts a fresh cycle
        private bool _hadHit;                 // chooses the "no more"/"not found" message
        private int _suppressDepth;           // ignore our own selection moves
        private bool _busy;                   // one search (and its modal) at a time
        private RegexHelpDialog? _regexHelp;

        private static readonly IBrush RegexBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE0)); // light yellow

        // Parameterless ctor (MW2 dialog convention — keeps the XAML runtime loader happy); the editor
        // and host are bound via Attach before the dialog is shown.
        public FindDialog()
        {
            InitializeComponent();

            FindNextButton.Click += (_, _) => _ = DoFindAsync(reverse: false);
            CancelButton.Click += (_, _) => Close();
            RegexCheck.IsCheckedChanged += (_, _) => ApplyRegexUi();
            RegexHelpButton.Click += (_, _) => OnRegexHelp();
        }

        private void OnRegexHelp()
        {
            _regexHelp?.Close();
            _regexHelp = new RegexHelpDialog();
            _regexHelp.Closed += (_, _) => _regexHelp = null;
            _regexHelp.Show(this);
        }

        public void Attach(TextEditor editor, MainWindow host)
        {
            _editor = editor;
            _host = host;

            // User caret/selection moves reset the Full-Document wrap origin (our own moves are suppressed).
            _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        }

        public string FindText => FindBox.Text ?? string.Empty;
        public bool HasQuery => !string.IsNullOrEmpty(FindBox.Text);

        // Called by the host for F3 / Shift+F3.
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
                    return; // treat as no match this pass
                }

                if (bestIdx != -1)
                {
                    _suppressDepth++;
                    try
                    {
                        // Put the caret ON the match (the original relied on Select to move it, which it
                        // did not — so nothing scrolled). Highlight the match now.
                        _editor.Select(bestIdx, bestLen);
                        _editor.CaretOffset = bestIdx;
                    }
                    finally { _suppressDepth--; }

                    // Reveal AFTER layout settles: a long, far-right line that AvaloniaEdit has not
                    // measured yet needs its visual geometry built first, or the caret's X reads stale.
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
    }
}
