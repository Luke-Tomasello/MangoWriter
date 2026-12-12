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

using System.Runtime.InteropServices;
using static MangoWriter.MainForm;
using static Utilities.Utilities;
namespace MangoWriter
{
    public class MangoTextBox : RichTextBox
    {
        #region RICHEDIT50W
        private const string RichEditClassName = "RICHEDIT50W"; // Or RICHEDIT60W if you're brave

        // Win32 messages for RichTextBox scroll control
        private const int EM_GETFIRSTVISIBLELINE = 0xCE;
        private const int EM_LINESCROLL = 0xB6;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassName = RichEditClassName;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            // MUST load MsftEdit.dll *before* base.OnHandleCreated()
            NativeMethods.LoadLibrary("MsftEdit.dll");

            base.OnHandleCreated(e);
        }

        private static class NativeMethods
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr LoadLibrary(string lpFileName);
        }
        #endregion RICHEDIT50W

        public event EventHandler ZoomInRequested;
        public event EventHandler ZoomOutRequested;
        public event EventHandler ZoomResetRequested;

        public enum ZoomCommand
        {
            In,
            Out,
            Reset
        }

        public MangoTextBox()
        {
            // Initial line tracking
            UpdateLineStarts();

            // Monitor changes
            this.TextChanged += (s, e) => UpdateLineStarts();
        }
        public event EventHandler ContentChanged;

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            ContentChanged?.Invoke(this, EventArgs.Empty);
        }
        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            this.ContextMenuStrip = null;
        }

        // Shift+Enter → insert hard newline (\n), not soft break
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && e.Shift)
            {
                e.SuppressKeyPress = true;
                SelectedText = "\n";
                return;
            }
            base.OnKeyDown(e);
        }
        // Intercept clipboard key combos
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Modern shortcuts
            if (keyData == (Keys.Control | Keys.C)) { Copy(); return true; }
            if (keyData == (Keys.Control | Keys.X)) { Cut(); return true; }
            if (keyData == (Keys.Control | Keys.V)) { Paste(); return true; }

            // Classic CUA shortcuts
            if (keyData == (Keys.Shift | Keys.Delete)) { Cut(); return true; }         // Shift+Del = Cut
            if (keyData == (Keys.Control | Keys.Insert)) { Copy(); return true; }      // Ctrl+Ins = Copy
            if (keyData == (Keys.Shift | Keys.Insert)) { Paste(); return true; }       // Shift+Ins = Paste


            if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.Add))
            {
                ZoomInRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }
            if (keyData == (Keys.Control | Keys.OemMinus) || keyData == (Keys.Control | Keys.Subtract))
            {
                ZoomOutRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }
            if (keyData == (Keys.Control | Keys.D0))
            {
                ZoomResetRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Intercept Windows messages
        protected override void WndProc(ref Message m)
        {
            const int WM_COPY = 0x0301;
            const int WM_CUT = 0x0300;
            const int WM_PASTE = 0x0302;

            const int EM_CUT = 0x0430;
            const int EM_COPY = 0x0431;
            const int EM_PASTE = 0x0432;

            const int WM_MOUSEACTIVATE = 0x0021;
            const int MA_ACTIVATE = 1;   // deliver click

            // Keep this — makes the first click both activate AND deliver to the editor
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_ACTIVATE;
                return;
            }

            // ✂️ Clipboard-related message override
            switch (m.Msg)
            {
                case WM_COPY:
                case EM_COPY:
                    Copy(); return;

                case WM_CUT:
                case EM_CUT:
                    Cut(); return;

                case WM_PASTE:
                case EM_PASTE:
                    Paste(); return;
            }

            base.WndProc(ref m);
        }
#if false
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                if (!Focused) Focus();
                int idx = GetCharIndexFromPosition(e.Location);
                if (idx < 0) idx = 0;
                SelectionStart = idx;
                SelectionLength = 0;
            }

            else if (e.Button == MouseButtons.Left && e.Clicks == 1)
            {
                if (!Focused) Focus();
                int idx = GetCharIndexFromPosition(e.Location);
                if (idx < 0) idx = 0;
                SelectionStart = idx;
                SelectionLength = 0;
            }
            base.OnMouseDown(e);
        }
#endif

        // RichEdit wrap toggle via EM_SETTARGETDEVICE without nuking undo/menu.
        // Why this exists:
        //  - Flipping RichTextBox.WordWrap reflows text (EM_SETTARGETDEVICE under the hood),
        //    which often clears the undo stack and can disrupt context-menu routing.
        //  - Driving wrap directly with EM_SETTARGETDEVICE (NULL HDC) avoids those side effects.
        //
        // Usage:
        //  textBox.EnableWrap(true);   // wrap to control width (normal word wrap)
        //  textBox.EnableWrap(false);  // no wrap (long lines flow horizontally)
        //
        // Notes:
        //  • No need to touch WordWrap at runtime—leave it alone.
        //  • If you want a horizontal scrollbar in “no wrap” mode, set this once at init:
        //        WordWrap = false;  // one-time, before the control is shown
        //        ScrollBars = RichTextBoxScrollBars.ForcedBoth;
        //  • We freeze redraw during the switch, and restore caret/scroll afterwards.

        private const int WM_SETREDRAW = 0x000B;
        private const int EM_SETTARGETDEVICE = 0x0448; // RichEdit: set target device & line width

        //[System.Runtime.InteropServices.DllImport("user32.dll")]
        //private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public void EnableWrap(bool on)
        {
            // Preserve caret/selection so the UI doesn’t “jump”.
            int selStart = SelectionStart;
            int selLen = SelectionLength;

            // Freeze repaint to avoid flicker while flipping wrap mode.
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)0, IntPtr.Zero);
            try
            {
                if (on)
                {
                    // ✅ Wrap ON: NULL HDC + dx=0  → wrap to the control/window width.
                    SendMessage(Handle, EM_SETTARGETDEVICE, IntPtr.Zero, IntPtr.Zero);
                }
                else
                {
                    // ✅ Wrap OFF (the famous “dc=0, width=1” incantation):
                    //    NULL HDC + dx=1 tells RichEdit to *not* soft-wrap lines.
                    //    (Yes, “1” looks odd—this is the documented RichEdit behavior.)
                    SendMessage(Handle, EM_SETTARGETDEVICE, IntPtr.Zero, (IntPtr)1);
                }

                // Restore UX state.
                Select(selStart, selLen);
                ScrollToCaret();
            }
            finally
            {
                // Resume repaint and refresh.
                SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                Invalidate();
            }
        }

        public new void Cut()
        {
            string selectedText = this.SelectedText;
            if (string.IsNullOrEmpty(selectedText))
                return;

            if (MainForm.AllowPlaintextClipboard)
            {
                Clipboard.SetText(selectedText);
                SetStatusText("Plaintext cut to clipboard (plaintext mode enabled).", temporary: true, StatusMode.Warning);
            }
            else
            {
                // 🔒 Require password if not already cached
                if (CryptoWrapper.Password == null)
                {
                    bool canceled;
                    byte[] input = MainForm.PromptForPassword(CryptoWrapper.PasswordVerify(), out canceled);
                    if (canceled || input == null || input.Length == 0)
                        return;

                    CryptoWrapper.Password = input;
                }

                byte[] encryptedBytes = CryptoWrapper.Encrypt(selectedText);
                Clipboard.SetData("MangoEncrypted", encryptedBytes);
                SetStatusText("Encrypted content cut to clipboard.", temporary: true, StatusMode.Information);
            }

            // ✂️ Clear selection after cut regardless of mode
            this.SelectedText = "";
        }

        public new void Copy()
        {
            string selectedText = this.SelectedText;
            if (string.IsNullOrEmpty(selectedText))
                return;

            if (MainForm.AllowPlaintextClipboard)
            {
                Clipboard.SetText(selectedText);
                SetStatusText("Plaintext copied to clipboard (plaintext mode enabled).", temporary: true, StatusMode.Warning);
            }
            else
            {
                if (CryptoWrapper.Password == null)
                {
                    bool canceled;
                    byte[] input = MainForm.PromptForPassword(CryptoWrapper.PasswordVerify(), out canceled);
                    if (canceled || input == null || input.Length == 0)
                        return;

                    CryptoWrapper.Password = input;
                }

                byte[] encryptedBytes = CryptoWrapper.Encrypt(selectedText);
                Clipboard.SetData("MangoEncrypted", encryptedBytes);
                SetStatusText("Encrypted content copied to clipboard.", temporary: true, StatusMode.Information);
            }
        }
        public new void Paste()
        {
            if (Clipboard.ContainsData("MangoEncrypted"))
            {
                if (CryptoWrapper.Password == null)
                {
                    bool canceled;
                    byte[] input = MainForm.PromptForPassword(CryptoWrapper.PasswordVerify(), out canceled);
                    if (canceled || input == null || input.Length == 0)
                        return;

                    CryptoWrapper.Password = input; // ✅ ownership transferred
                }

                if (Clipboard.GetData("MangoEncrypted") is byte[] encryptedBytes)
                {
                    if (!CryptoWrapper.MatchKeyfileHint(encryptedBytes))
                    {
                        SetStatusText("Clipboard content was encrypted with a different keyfile.", temporary: true, StatusMode.Error);
                        Dialogs.ShieldDialog.Show("This clipboard content was encrypted with a different keyfile.", "KeyFile Mismatch");
                        SecurityLogger.Log("Clipboard paste failed: key file mismatch.", category: "Clipboard");
                        return;
                    }

                    try
                    {
                        string decryptedText = CryptoWrapper.Decrypt(encryptedBytes, out _);
                        if (!string.IsNullOrEmpty(decryptedText))
                        {
                            // Replace selected text — this behaves like "typing", so it's undoable.
                            SelectedText = NormalizeNewlinesAndSpaces(decryptedText);
                            SetStatusText("Pasted encrypted clipboard content.", temporary: true, MainForm.StatusMode.Success);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Failed to decrypt MangoEncrypted clipboard data:\n" + ex.Message,
                            "Paste Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        SecurityLogger.Log("Clipboard paste failed: decryption error.", category: "Clipboard");
                        SetStatusText("Decryption failed — wrong password or key file?", temporary: true, StatusMode.Error);
                        return;
                    }
                }
            }
            else if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText();
                if (!string.IsNullOrEmpty(text))
                {
                    // Replace selected text — this behaves like "typing", so it's undoable.
                    SelectedText = NormalizeNewlinesAndSpaces(text);
                    SetStatusText("Pasted plain text from clipboard.", temporary: true, MainForm.StatusMode.Success);
                }
            }
            else
            {
                SetStatusText("Clipboard does not contain pasteable content.",
                    temporary: true, MainForm.StatusMode.Warning);
            }
        }
        private void SetStatusText(string text, bool temporary = false, StatusMode mode = StatusMode.Normal)
        {
            if (this.FindForm() is MainForm mainForm)
            {
                mainForm.SetStatusText(text, temporary, mode);
            }
        }

        #region Line Management
        private List<int> _lineStarts = new List<int>();

        public void UpdateLineStarts()
        {
            _lineStarts.Clear();
            _lineStarts.Add(0);
            string text = this.Text;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    _lineStarts.Add(i + 1);
                }
            }
        }

        public int GetLogicalLineFromCharIndex(int charIndex)
        {
            if (charIndex < 0 || charIndex > this.TextLength) return -1;
            int left = 0, right = _lineStarts.Count - 1;
            while (left <= right)
            {
                int mid = left + (right - left) / 2;
                if (_lineStarts[mid] <= charIndex)
                {
                    left = mid + 1;
                }
                else
                {
                    right = mid - 1;
                }
            }
            return right;
        }

        public int GetCharIndexFromLogicalLine(int lineNumber)
        {
            if (lineNumber < 0 || lineNumber >= _lineStarts.Count) return -1;
            return _lineStarts[lineNumber];
        }

        public int LogicalLineCount => _lineStarts.Count;
        #endregion Line Management

        public int GetScrollPos()
        {
            return SendMessage(this.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();
        }

        public void SetScrollPos(int line)
        {
            // Scroll to the requested line (approximate)
            SendMessage(this.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)line);
        }
    }
}
