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

using System.Globalization;
using System.Text;

namespace MangoWriter
{
    public partial class MainForm
    {
        private Dialogs.RedactionDialog activeRedactionDialog;
        private void OnRedact(object sender, EventArgs e)
        {
            var tb = textBox;
            int start = tb.SelectionStart;
            int length = tb.SelectionLength;

            // If no selection, redact the next grapheme (emoji-safe)
            if (length == 0)
            {
                if (start >= tb.TextLength) return;
                length = NextTextElementLength(tb.Text, start);
                if (length <= 0) return;
                tb.Select(start, length);
            }

            // Create dummy, measure+mask, then scrub & dispose
            using var dummy = CreateMeasureRtb(tb);
            string masked = MaskUsingDummy(dummy, tb.SelectedText, '\u2588');

            tb.SelectedText = masked;          // single undo step
            tb.Select(start, masked.Length);   // optional: keep selection visible
        }

        private void OnRedaction(object sender, EventArgs e)
        {
            if (activeRedactionDialog == null || activeRedactionDialog.IsDisposed)
            {
                activeRedactionDialog = new Dialogs.RedactionDialog(this.textBox, RedactionPresetManager.Instance);
                lastSearch = activeRedactionDialog.FindText; // Initialize lastSearch
                lastSearchIndex = textBox.SelectionStart;
                activeRedactionDialog.Show(this); // Show modelessly
            }
            else if (!activeRedactionDialog.Visible)
            {
                lastSearch = activeRedactionDialog.FindText; // Update lastSearch
                lastSearchIndex = textBox.SelectionStart;
                activeRedactionDialog.Show(this); // Re-show if hidden
            }

            activeRedactionDialog.BringToFront(); // Always raise it

        }

        public static RichTextBox CreateMeasureRtb(TextBoxBase source)
        {
            // Parent to same top-level for correct DPI context
            Control parent = source.TopLevelControl ?? source.FindForm();

            var rtb = new RichTextBox
            {
                Multiline = false,
                WordWrap = false,
                BorderStyle = BorderStyle.None,
                ScrollBars = RichTextBoxScrollBars.None,
                RightMargin = int.MaxValue, // prevent wrapping
                DetectUrls = false,
                ShortcutsEnabled = false,
                ReadOnly = true,
                Visible = false,
                Size = new Size(10000, 48),
                RightToLeft = source.RightToLeft
            };

            // Force Segoe UI family but copy size/style from the real editor
            var srcFont = source.Font;
            rtb.Font = new Font("Segoe UI", srcFont.SizeInPoints, srcFont.Style, GraphicsUnit.Point);

            // Optional: mirror tab stops if you use tabs in documents
            // try { rtb.SelectionTabs = (source as RichTextBox)?.SelectionTabs ?? Array.Empty<int>(); } catch {}

            // Add to parent for DPI-correct layout; remove when disposed
            if (parent != null) parent.Controls.Add(rtb);
            rtb.CreateControl(); // ensure handle
            rtb.Disposed += (_, __) => { try { parent?.Controls.Remove(rtb); } catch { } };

            return rtb;
        }

        private static float MeasureWithDummy(RichTextBox dummy, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;

            // Use a sentinel so we can compute width(text) = x(sentinelStart) - x(0)
            const string Sentinel = "aa";
            dummy.Text = text + Sentinel;

            // Left edge of first char and start of sentinel
            Point p0 = dummy.GetPositionFromCharIndex(0);
            Point pSent = dummy.GetPositionFromCharIndex(text.Length);

            // SCRUB immediately (minimize lifetime of sensitive text)
            dummy.Text = string.Empty;

            return Math.Max(0, pSent.X - p0.X);
        }

        private static string MaskLineByDummy(RichTextBox dummy, string line, char maskChar)
        {
            float targetPx = MeasureWithDummy(dummy, line);

            var mask = new StringBuilder(Math.Max(1, line.Length));
            string lastGood = string.Empty;
            float lastGoodPx = 0f;

            // Append while it still fits (never overrun original width)
            while (true)
            {
                string candidate = mask.ToString() + maskChar;
                float candPx = MeasureWithDummy(dummy, candidate); // mask text is non-sensitive

                if (candPx <= targetPx + 0.1f) // tiny tolerance
                {
                    mask.Append(maskChar);
                    lastGood = candidate;
                    lastGoodPx = candPx;
                }
                else break;
            }

            string finalMask = string.IsNullOrEmpty(lastGood) ? maskChar.ToString() : lastGood;
            float finalPx = string.IsNullOrEmpty(lastGood) ? MeasureWithDummy(dummy, finalMask) : lastGoodPx;

            //Debug.WriteLine($"[Redact/RTB] targetPx={targetPx:F1} maskPx={finalPx:F1} blocks={finalMask.Length}");
            return finalMask;
        }

        private static (string line, string sep, int nextIndex) ReadPhysicalLine(string text, int i)
        {
            int start = i;
            while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;

            string sep = "";
            if (i < text.Length)
            {
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                { sep = "\r\n"; i += 2; }
                else { sep = text[i].ToString(); i += 1; }
            }

            string line = text.Substring(start, i - start - sep.Length);
            return (line, sep, i);
        }

        public static string MaskUsingDummy(RichTextBox dummy, string selection, char maskChar)
        {
            var sb = new StringBuilder(selection.Length);
            int i = 0, lineIdx = 0;
            while (i < selection.Length)
            {
                var (line, sep, next) = ReadPhysicalLine(selection, i);

                if (line.Length > 0)
                    sb.Append(MaskLineByDummy(dummy, line, maskChar));
                //else
                //    Debug.WriteLine($"[Redact/RTB] line {lineIdx}: (empty)");

                sb.Append(sep);
                i = next;
                lineIdx++;
            }
            return sb.ToString();
        }

        private static int NextTextElementLength(string text, int startIndex)
        {
            if (startIndex >= text.Length) return 0;
            var e = StringInfo.GetTextElementEnumerator(text, startIndex);
            return e.MoveNext() ? e.GetTextElement().Length : 0;
        }
        private void RedactInTextBox(TextBoxBase tb)
        {
            int start = tb.SelectionStart;
            int length = tb.SelectionLength;

            // If no selection, redact the next grapheme
            if (length == 0)
            {
                if (start >= tb.TextLength) return;
                length = NextTextElementLength(tb.Text, start);
                if (length <= 0) return;
                tb.Select(start, length);
            }

            // Create dummy, measure+mask, then scrub & dispose (keeps attack surface tiny)
            using var dummy = CreateMeasureRtb(tb);
            string masked = MaskUsingDummy(dummy, tb.SelectedText, '\u2588');

            tb.SelectedText = masked;        // single undo step
            tb.Select(start, masked.Length); // optional: keep selection visible
        }

    }
}
