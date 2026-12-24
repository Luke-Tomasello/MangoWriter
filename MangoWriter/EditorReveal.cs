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
using Avalonia;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;

namespace MangoWriter
{
    // Shared "scroll a found match into view" logic for the Find and Find & Replace dialogs, so the
    // (hard-won) reveal behavior can't drift between them. ScrollTo handles the vertical and word-wrapped
    // cases; AvaloniaEdit does NOT scroll horizontally to a document position on its own, so the
    // horizontal reveal is done explicitly against the match's pixel rectangle.
    internal static class EditorReveal
    {
        // The caller should already have selected the match and put the caret on it. Post this at
        // Background priority so the selection/caret layout has settled before we read geometry.
        public static void RevealMatch(TextEditor editor, int offset, int length)
        {
            if (offset < 0 || offset > (editor.Document?.TextLength ?? 0)) return;

            var loc = editor.Document!.GetLocation(offset);
            editor.ScrollTo(loc.Line, loc.Column); // vertical + wrapped visual line

            if (editor.WordWrap) return; // no horizontal scroll when wrapping

            // Horizontal reveal runs in a SECOND layout cycle: the vertical ScrollTo above only builds the
            // target line's visual geometry on the next layout pass, so the match's pixel span is not known
            // until then.
            Dispatcher.UIThread.Post(() => RevealHorizontal(editor, offset, length), DispatcherPriority.Background);
        }

        private static void RevealHorizontal(TextEditor editor, int offset, int length)
        {
            var doc = editor.Document;
            if (editor.WordWrap || doc == null || offset < 0 || offset > doc.TextLength) return;

            // Build a rect spanning the WHOLE match (start..end), not just the caret point — otherwise a
            // match near the right edge reveals its start and clips the rest of the word. GetVisualPosition
            // and MakeVisible both work in TextView (document) coordinates, so the span is consistent.
            // MakeVisible is used (not ScrollToHorizontalOffset, which does not reach the ScrollViewer that
            // owns horizontal translation).
            var tv = editor.TextArea.TextView;
            int end = Math.Min(offset + length, doc.TextLength);
            Point p1 = tv.GetVisualPosition(new TextViewPosition(doc.GetLocation(offset)), VisualYPosition.LineTop);
            Point p2 = tv.GetVisualPosition(new TextViewPosition(doc.GetLocation(end)), VisualYPosition.LineBottom);
            tv.MakeVisible(new Rect(p1, p2).Inflate(40)); // pad so the match isn't flush against the edge
        }
    }
}
