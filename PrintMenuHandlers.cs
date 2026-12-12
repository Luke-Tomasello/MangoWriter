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

using System.Drawing.Printing;
using System.Runtime.InteropServices; // Needed for RECT and FormatRange

namespace MangoWriter
{
    public partial class MainForm
    {
        private RichTextBox printBuffer;
        private int printCharIndex;
        private int currentPage;
        private int printFromPage;
        private int printToPage;

        private string printHeader = string.Empty;
        private string printFooter = string.Empty;

        private void PrintDocument_BeginPrint(object sender, PrintEventArgs e)
        {
            // Preview and Print both trigger BeginPrint → EndPrint cycle.
            // Because PrintPreviewDialog performs rendering *before* ShowDialog() returns,
            // EndPrint may fire while the preview dialog is still visible.
            // Therefore, we defensively reinitialize printBuffer here in case it was disposed
            // by an earlier render-pass (e.g. from preview).
            //
            // 🔐 Bonus: This behavior ensures sensitive print data is reliably cleared
            // after all rendering, including previews.
            if (printBuffer == null)
            {
                // Lazy init — now works for both preview and actual print
                PreparePrintBuffer();
            }
            printCharIndex = 0;
            currentPage = 1;

            if (printDocument.PrinterSettings.PrintRange == PrintRange.SomePages)
            {
                printFromPage = printDocument.PrinterSettings.FromPage;
                printToPage = printDocument.PrinterSettings.ToPage;
            }
            else
            {
                printFromPage = 1;
                printToPage = int.MaxValue;
            }
        }

        private void PrintDocument_PrintPage(object sender, PrintPageEventArgs e)
        {
            var font = printBuffer.Font;
            var text = printBuffer.Text;
            var bounds = e.MarginBounds;
            int charsFitted, linesFilled;

            // Define header/footer font and layout
            var headerFooterFont = new Font(font.FontFamily, 10f, FontStyle.Regular);
            const float headerFooterPadding = 15f; // 0.15" padding in hundredths of an inch
            var headerBounds = new RectangleF(bounds.Left, bounds.Top - headerFooterPadding - headerFooterFont.Height, bounds.Width, headerFooterFont.Height);
            var footerBounds = new RectangleF(bounds.Left, bounds.Bottom + headerFooterPadding, bounds.Width, headerFooterFont.Height);

            // Process header/footer strings
            string headerText = ProcessHeaderFooter(printHeader, currentPage);
            string footerText = ProcessHeaderFooter(printFooter, currentPage);

            // Draw header if present
            if (!string.IsNullOrEmpty(headerText))
            {
                DrawHeaderFooter(e.Graphics, headerText, headerBounds, headerFooterFont);
            }

            // Skip pages before FromPage
            if (currentPage < printFromPage)
            {
                e.Graphics.MeasureString(text.AsSpan(printCharIndex), font, bounds.Size, StringFormat.GenericTypographic, out charsFitted, out linesFilled);
                printCharIndex += charsFitted;
                currentPage++;
                e.HasMorePages = true;
                return;
            }

            // Draw main text
            e.Graphics.MeasureString(text.AsSpan(printCharIndex), font, bounds.Size, StringFormat.GenericTypographic, out charsFitted, out linesFilled);
            e.Graphics.DrawString(text.Substring(printCharIndex, charsFitted), font, Brushes.Black, bounds, StringFormat.GenericTypographic);

            // Draw footer if present
            if (!string.IsNullOrEmpty(footerText))
            {
                DrawHeaderFooter(e.Graphics, footerText, footerBounds, headerFooterFont);
            }

            printCharIndex += charsFitted;
            currentPage++;

            e.HasMorePages = printCharIndex < text.Length && currentPage <= printToPage;
        }

        private string ProcessHeaderFooter(string template, int pageNumber)
        {
            if (string.IsNullOrEmpty(template))
                return string.Empty;

            string result = template;
            string fileName = DocumentName; // Use DocumentName property from MainForm

            // Replace tags
            result = result.Replace("&d", DateTime.Now.ToShortDateString());
            result = result.Replace("&t", DateTime.Now.ToShortTimeString());
            result = result.Replace("&f", fileName);
            result = result.Replace("&p", pageNumber.ToString());

            // Handle alignment: &l (left), &c (center), &r (right)
            string left = "", center = "", right = "";
            int pos = 0;

            while (pos < result.Length)
            {
                if (result[pos] == '&')
                {
                    if (pos + 1 < result.Length)
                    {
                        char next = result[pos + 1];
                        int end = result.IndexOf('&', pos + 2);
                        if (end == -1) end = result.Length;

                        string part = result.Substring(pos + 2, end - (pos + 2));
                        if (next == 'l') left += part;
                        else if (next == 'c') center += part;
                        else if (next == 'r') right += part;
                        pos = end;
                    }
                    else break;
                }
                else
                {
                    int nextTag = result.IndexOf('&', pos);
                    if (nextTag == -1) nextTag = result.Length;
                    left += result.Substring(pos, nextTag - pos);
                    pos = nextTag;
                }
            }

            // Combine parts with proper spacing
            return $"{left}{new string(' ', Math.Max(0, 20 - left.Length))}{center}{new string(' ', Math.Max(0, 20 - center.Length))}{right}";
        }

        private void DrawHeaderFooter(Graphics g, string text, RectangleF bounds, Font font)
        {
            // Split text into left, center, right based on spacing
            string[] parts = text.Split(new[] { new string(' ', 20) }, StringSplitOptions.None);
            string left = parts.Length > 0 ? parts[0] : "";
            string center = parts.Length > 1 ? parts[1] : "";
            string right = parts.Length > 2 ? parts[2] : "";

            // Draw left-aligned
            if (!string.IsNullOrEmpty(left))
                g.DrawString(left, font, Brushes.Black, bounds.Left, bounds.Top, StringFormat.GenericTypographic);

            // Draw center-aligned
            if (!string.IsNullOrEmpty(center))
            {
                var size = g.MeasureString(center, font);
                float x = bounds.Left + (bounds.Width - size.Width) / 2;
                g.DrawString(center, font, Brushes.Black, x, bounds.Top, StringFormat.GenericTypographic);
            }

            // Draw right-aligned
            if (!string.IsNullOrEmpty(right))
            {
                var size = g.MeasureString(right, font);
                float x = bounds.Right - size.Width;
                g.DrawString(right, font, Brushes.Black, x, bounds.Top, StringFormat.GenericTypographic);
            }
        }

        private void PrintDocument_EndPrint(object sender, PrintEventArgs e)
        {
            printBuffer?.Dispose();
            printBuffer = null;
            // we don't know if it was a print or print preview
            SetStatusText("Rendering operation complete", temporary: true, StatusMode.Information);
        }

        private void OnPrintClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(textBox.Text))
            {
                MessageBox.Show("There is no content to print.", "Nothing to Print", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!RequirePasswordGate("Print"))
                return;

            using var dlg = new PrintDialog
            {
                Document = printDocument,
                UseEXDialog = true,
                AllowSelection = true,
                AllowSomePages = false,
                AllowCurrentPage = false
            };

            if (dlg.ShowDialog() == DialogResult.OK)
            {
                PreparePrintBuffer();
                printDocument.Print();
            }
        }

        private void OnPrintPreviewClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(textBox.Text))
            {
                MessageBox.Show("There is no content to preview.", "Nothing to Preview", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!RequirePasswordGate("Print Preview"))
                return;

            if (!string.IsNullOrEmpty(textBox.SelectedText))
            {
                printDocument.PrinterSettings.PrintRange = PrintRange.Selection;
            }
            else
            {
                printDocument.PrinterSettings.PrintRange = PrintRange.AllPages;
            }

            PreparePrintBuffer(); // sets printBuffer based on PrintRange (Selection vs All)

            using var dlg = new PrintPreviewDialog
            {
                Document = printDocument
            };
            dlg.ShowDialog();
        }

        private void OnPageSetupClick(object sender, EventArgs e)
        {


            // Extract current margins in hundredths of an inch
            var settings = printDocument.DefaultPageSettings;
            float leftInch = settings.Margins.Left / 100f;
            float rightInch = settings.Margins.Right / 100f;
            float topInch = settings.Margins.Top / 100f;
            float bottomInch = settings.Margins.Bottom / 100f;

            using var dlg = new Dialogs.PageSetupDialog
            {
                MarginLeft = leftInch,
                MarginRight = rightInch,
                MarginTop = topInch,
                MarginBottom = bottomInch,
                Header = printHeader,
                Footer = printFooter
            };

            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                // Save updated margins (convert inches to hundredths)
                settings.Margins = new Margins(
                    (int)(dlg.MarginLeft * 100),
                    (int)(dlg.MarginRight * 100),
                    (int)(dlg.MarginTop * 100),
                    (int)(dlg.MarginBottom * 100));

                // Save updated header/footer
                printHeader = dlg.Header;
                printFooter = dlg.Footer;

                SetStatusText("Page setup updated", temporary: true, StatusMode.Information);
            }
        }

        private void PreparePrintBuffer()
        {
            if (printDocument.PrinterSettings.PrintRange == PrintRange.Selection &&
                !string.IsNullOrEmpty(textBox.SelectedText))
            {
                printBuffer = new RichTextBox
                {
                    Font = zoomManager.BaseFont,
                    Text = textBox.SelectedText
                };
            }
            else
            {
                printBuffer = new RichTextBox
                {
                    Font = zoomManager.BaseFont,
                    Text = textBox.Text
                };
            }

            printCharIndex = 0;
            currentPage = 1;
        }
    }

    public static class RichTextBoxPrintExtension
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_USER = 0x0400;
        private const int EM_FORMATRANGE = WM_USER + 57;

        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        private struct CHARRANGE
        {
            public int cpMin;
            public int cpMax;
        }

        private struct FORMATRANGE
        {
            public IntPtr hdc;
            public IntPtr hdcTarget;
            public RECT rc;
            public RECT rcPage;
            public CHARRANGE chrg;
        }

        public static int Print(this RichTextBox box, int charFrom, int charTo, PrintPageEventArgs e)
        {
            FORMATRANGE fmtRange;
            fmtRange.chrg.cpMin = charFrom;
            fmtRange.chrg.cpMax = charTo;

            IntPtr hdc = e.Graphics.GetHdc(); // ✅ Call ONCE
            try
            {
                fmtRange.hdc = hdc;
                fmtRange.hdcTarget = hdc;

                fmtRange.rc = fmtRange.rcPage = new RECT
                {
                    Top = HundredthsInchToTwips(e.MarginBounds.Top),
                    Bottom = HundredthsInchToTwips(e.MarginBounds.Bottom),
                    Left = HundredthsInchToTwips(e.MarginBounds.Left),
                    Right = HundredthsInchToTwips(e.MarginBounds.Right)
                };

                IntPtr wParam = new IntPtr(1); // render
                IntPtr lParam = Marshal.AllocCoTaskMem(Marshal.SizeOf(fmtRange));
                Marshal.StructureToPtr(fmtRange, lParam, false);

                int result = SendMessage(box.Handle, EM_FORMATRANGE, wParam, lParam).ToInt32();

                Marshal.FreeCoTaskMem(lParam);
                return result;
            }
            finally
            {
                e.Graphics.ReleaseHdc(hdc); // ✅ Always release
            }
        }

        private static int HundredthsInchToTwips(int n)
        {
            return (int)(n * 14.4);
        }
    }
}