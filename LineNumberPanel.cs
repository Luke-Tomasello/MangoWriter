/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    public class LineNumberPanel : Panel
    {
        private readonly MangoTextBox _textBox;
        private int _currentLine = -1;
        private readonly Font _fixedFont = new Font("Consolas", 12f);

        public LineNumberPanel(MangoTextBox textBox)
        {
            _textBox = textBox ?? throw new ArgumentNullException(nameof(textBox));
            DoubleBuffered = true;
            BackColor = Color.LightGray;
            ForeColor = Color.DarkBlue;

            // Subscribe to events for redraw
            _textBox.TextChanged += OnTextBoxChanged;
            _textBox.VScroll += OnTextBoxVScroll;
            _textBox.Resize += OnTextBoxResize;
            _textBox.FontChanged += OnTextBoxFontChanged;
            _textBox.SelectionChanged += OnTextBoxSelectionChanged;

            _textBox.UpdateLineStarts();
        }

        private void OnTextBoxChanged(object sender, EventArgs e)
        {
            _textBox.UpdateLineStarts();
            UpdateWidth();
            Invalidate();
        }

        private void OnTextBoxVScroll(object sender, EventArgs e)
        {
            UpdateWidth();
            Invalidate();
        }

        private void OnTextBoxResize(object sender, EventArgs e)
        {
            UpdateWidth();
            Invalidate();
        }

        private void OnTextBoxFontChanged(object sender, EventArgs e)
        {
            UpdateWidth();
            Invalidate();
        }

        private void OnTextBoxSelectionChanged(object sender, EventArgs e)
        {
            int newLine = _textBox.GetLogicalLineFromCharIndex(_textBox.SelectionStart) + 1;
            if (newLine != _currentLine)
            {
                _currentLine = newLine;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            if (_textBox.TextLength == 0)
            {
                e.Graphics.DrawString("1", _fixedFont, new SolidBrush(ForeColor), Width - e.Graphics.MeasureString("1", _fixedFont).Width - 4, 0);
                return;
            }

            int firstCharIndex = _textBox.GetCharIndexFromPosition(new Point(0, 0));
            int firstLogicalLine = _textBox.GetLogicalLineFromCharIndex(firstCharIndex);

            int lastCharIndex = _textBox.GetCharIndexFromPosition(new Point(0, ClientSize.Height - 1));
            int lastLogicalLine = _textBox.GetLogicalLineFromCharIndex(lastCharIndex);

            if (firstLogicalLine < 0 || lastLogicalLine < 0) return;

            using (Brush brush = new SolidBrush(ForeColor))
            using (Brush boldBrush = new SolidBrush(Color.Black))
            using (Font boldFont = new Font(_fixedFont, FontStyle.Bold))
            {
                for (int line = firstLogicalLine; line <= lastLogicalLine; line++)
                {
                    int charIndex = _textBox.GetCharIndexFromLogicalLine(line);
                    Point pos = _textBox.GetPositionFromCharIndex(charIndex);

                    if (pos.Y >= 0 && pos.Y < ClientSize.Height)
                    {
                        string num = (line + 1).ToString();
                        bool isCurrent = (line + 1) == _currentLine;
                        Font drawFont = isCurrent ? boldFont : _fixedFont;
                        Brush drawBrush = isCurrent ? boldBrush : brush;

                        SizeF size = e.Graphics.MeasureString(num, drawFont);
                        float x = Width - size.Width - 4;

                        e.Graphics.DrawString(num, drawFont, drawBrush, x, pos.Y);
                    }
                }
            }
        }

        public void UpdateWidth()
        {
            int maxVisibleLineNumber = 999;
            try
            {
                int firstCharIndex = _textBox.GetCharIndexFromPosition(new Point(0, 0));
                int lastCharIndex = _textBox.GetCharIndexFromPosition(new Point(0, ClientSize.Height - 1));

                int firstLogicalLine = _textBox.GetLogicalLineFromCharIndex(firstCharIndex);
                int lastLogicalLine = _textBox.GetLogicalLineFromCharIndex(lastCharIndex);

                maxVisibleLineNumber = Math.Max(1, lastLogicalLine + 1);
            }
            catch { }

            string maxNum = maxVisibleLineNumber.ToString();

            using (Graphics g = CreateGraphics())
            {
                SizeF size = g.MeasureString(maxNum, _fixedFont);
                int newWidth = Math.Max(40, (int)size.Width + 12);
                if (newWidth != Width)
                {
                    Width = newWidth;
                    if (Parent?.Parent is SplitContainer sc)
                        sc.SplitterDistance = newWidth;
                }
            }
        }
    }
}