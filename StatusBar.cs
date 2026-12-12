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

using System.Reflection;

namespace MangoWriter
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;
    using Utilities;

    public partial class MainForm
    {
        public enum StatusMode
        {
            Success,     // ✅ Green or positive indicator
            Information, // ℹ️ Blue or neutral info
            Warning,     // ⚠️ Yellow or cautionary indicator
            Error,       // ❌ Red or failure indicator
            Normal       // Normal/idle message
        }

        private StatusStrip _statusBar;
        private ToolStripStatusLabel _lockIconLabel;
        private ToolStripStatusLabel _statusTextLabel;
        private ToolStripStatusLabel _statusCipherLabel;
        private ToolStripStatusLabel _positionLabel;
        private ToolStripStatusLabel _zoomLabel;
        private ToolTip _toolTip;
        private bool _isLocked = false;
        // --- Status icon override state ---
        private bool _statusOverrideActive = false;   // true when a non-Normal StatusMode is active
        private bool _lockIconBlocked = false;        // blocks clicks while in override

        // Cached images (loaded once)
        private Image? _imgUnlock16;
        private Image? _imgLock16;
        private Image? _imgOk16;
        private Image? _imgWarn16;
        private Image? _imgError16;
        private Image? _imgInfo16;

        // Saved affordances for the lock icon while we override
        private string _savedLockToolTipText = "";

        private const string CipherTooltipText =
            "Encryption profile:\n" +
            "• Argon2id password hashing\n" +
            "• AES-GCM 256-bit encryption";

        private ToolStripItem[] _hidePriority = Array.Empty<ToolStripItem>();
        private void InitializeStatusBar()
        {
            _statusBar = new StatusStrip
            {
                Dock = DockStyle.Bottom,
                SizingGrip = false,
                ShowItemToolTips = true // hover shows full text even if truncated
            };

            // Re-fit on resize so we hide/unhide as space changes.
            _statusBar.SizeChanged += (s, e) =>
            {
                RestoreHiddenStatusItems();                  // start from clean slate
                FitForMessage(_statusTextLabel.Text ?? "");  // re-peel if needed
            };

            // Left: fixed-width lock icon (never hidden)
            _lockIconLabel = new ToolStripStatusLabel
            {
                IsLink = true,
                AutoSize = false,
                Width = 24,
                Height = 16,
                ImageAlign = ContentAlignment.MiddleCenter,
                Spring = false,
                Alignment = ToolStripItemAlignment.Left,
                Margin = new Padding(0, 0, 4, 0) // breathing room before the text
            };

            // Center/Left: the springy text label (expands/contracts to fill)
            _statusTextLabel = new ToolStripStatusLabel
            {
                Text = "Ready.",
                TextAlign = ContentAlignment.MiddleLeft,
                Spring = true,                        // fills remaining space
                Alignment = ToolStripItemAlignment.Left
            };

            // Right side: labels that can be hidden (rightmost first when space is tight)
            _statusCipherLabel = new ToolStripStatusLabel
            {
                Text = "[AES-GCM-256]",
                IsLink = false,
                AutoSize = false,
                Width = 100,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = SystemColors.Control,
                BorderSides = ToolStripStatusLabelBorderSides.All,
                BorderStyle = Border3DStyle.SunkenOuter,
                Margin = new Padding(0, 0, 0, 0),
                Alignment = ToolStripItemAlignment.Right
            };

            _positionLabel = new ToolStripStatusLabel
            {
                Text = "Ln 1, Col 1",
                TextAlign = ContentAlignment.MiddleRight,
                BorderSides = ToolStripStatusLabelBorderSides.Left,
                BorderStyle = Border3DStyle.Etched,
                AutoSize = false,
                Width = 100,
                Alignment = ToolStripItemAlignment.Right
            };

            _zoomLabel = new ToolStripStatusLabel
            {
                Text = "100%",
                TextAlign = ContentAlignment.MiddleRight,
                BorderSides = ToolStripStatusLabelBorderSides.Left,
                BorderStyle = Border3DStyle.Etched,
                AutoSize = false,
                Width = 60,
                Alignment = ToolStripItemAlignment.Right
            };

            // Load and cache icons
            _imgUnlock16 = LoadIcon("MangoWriter.unlock.ico");
            _imgLock16 = LoadIcon("MangoWriter.lock.ico");
            _imgError16 = LoadPng("MangoWriter.Images.error.16.png");
            _imgOk16 = LoadPng("MangoWriter.Images.okay.16.png");
            _imgWarn16 = LoadPng("MangoWriter.Images.warning.16.png");
            _imgInfo16 = LoadPng("MangoWriter.Images.Info.16.png");

            _lockIconLabel.Image = _imgUnlock16;

            // Click toggles lock/unlock (logic lives elsewhere)
            _lockIconLabel.Click += OnLockIconClick;

            // Order matters: left fixed icon, springy text, then right-aligned items
            _statusBar.Items.Add(_lockIconLabel);
            _statusBar.Items.Add(_statusTextLabel);
            _statusBar.Items.Add(_statusCipherLabel);
            _statusBar.Items.Add(_positionLabel);
            _statusBar.Items.Add(_zoomLabel);

            Controls.Add(_statusBar);

            _toolTip = new ToolTip
            {
                AutoPopDelay = 5000,
                InitialDelay = 500,
                ReshowDelay = 100,
                ShowAlways = true
            };

            var cipherTip = new ToolTip
            {
                OwnerDraw = true,
                AutoPopDelay = 5000,
                InitialDelay = 500,
                ReshowDelay = 100,
                ShowAlways = true
            };

            cipherTip.Draw += (sender, e) =>
            {
                e.Graphics.FillRectangle(Brushes.LightYellow, e.Bounds);
                e.Graphics.DrawRectangle(Pens.Black, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(
                    e.Graphics,
                    e.ToolTipText,
                    SystemFonts.DefaultFont,
                    e.Bounds,
                    Color.Black,
                    TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
            };

            #region _lockIconLabel
            _lockIconLabel.ToolTipText = "Lock session"; // initial state
            _lockIconLabel.MouseEnter += LockIcon_MouseEnter;
            _lockIconLabel.MouseLeave += LockIcon_MouseLeave;
            #endregion

            #region _statusCipherLabel
            _statusCipherLabel.MouseEnter += (s, e) =>
            {
                var screenPoint = TooltipHelper.CalcOffset(_statusBar, _statusCipherLabel.Bounds, CipherTooltipText);
                cipherTip.Show(CipherTooltipText, this, this.PointToClient(screenPoint), 6000);
            };
            _statusCipherLabel.MouseLeave += (s, e) => cipherTip.Hide(this);
            #endregion

            StartCaretPolling();

            // Optional: define hide priority for temporary long messages (peel off rightmost first)
            // If you have a field: private ToolStripItem[] _hidePriority;
            _hidePriority = new ToolStripItem[] { _zoomLabel, _positionLabel, _statusCipherLabel };
            // (Do NOT include _lockIconLabel or _statusTextLabel in this list.)
        }

        private Bitmap LoadIcon(string resourceName)
        {
            var asm = Assembly.GetExecutingAssembly();
            using Stream stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null)
                throw new InvalidOperationException($"Missing embedded resource: {resourceName}");

            Icon icon = new Icon(stream, new Size(16, 16));
            return icon.ToBitmap();
        }
        private static Image LoadPng(string resourceName)
        {
            var asm = Assembly.GetExecutingAssembly();
            using Stream stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null)
                throw new InvalidOperationException($"Missing embedded resource: {resourceName}");
            return Image.FromStream(stream);
        }

        // used from our fake lock overlay to disable the real lock overlay
        public void EnabeLockLabel() => _lockIconLabel.Enabled = true;
        public void DisabeLockLabel() => _lockIconLabel.Enabled = false;

        private void ApplyLockIconState()
        {
            // Restore the lock/unlock glyph and tooltip based on _isLocked
            if (_statusOverrideActive) return; // don't change icon while overriding
            if (_imgUnlock16 == null || _imgLock16 == null) return;

            _lockIconLabel.Image = _isLocked ? _imgLock16 : _imgUnlock16;
            _lockIconLabel.ToolTipText = _isLocked ? "Unlock session" : "Lock session";
        }

        private void BeginOrUpdateStatusIconOverride(StatusMode mode)
        {
            if (mode == StatusMode.Normal) return;

            if (!_statusOverrideActive)
            {
                _statusOverrideActive = true;
                _lockIconBlocked = true;

                // Save current tooltip; neutralize affordances
                _savedLockToolTipText = _lockIconLabel.ToolTipText ?? string.Empty;
                _lockIconLabel.ToolTipText = string.Empty;
                _lockIconLabel.IsLink = false;
            }

            // Swap to the appropriate status image
            Image? next = mode switch
            {
                StatusMode.Success => _imgOk16,
                StatusMode.Warning => _imgWarn16,
                StatusMode.Error => _imgError16,
                StatusMode.Information => _imgInfo16,
                _ => null
            };
            if (next != null)
                _lockIconLabel.Image = next;
        }

        private void EndStatusIconOverride()
        {
            if (!_statusOverrideActive) return;

            _statusOverrideActive = false;
            _lockIconBlocked = false;

            // Restore tooltip/affordances
            _lockIconLabel.IsLink = true;
            _lockIconLabel.ToolTipText = _savedLockToolTipText;

            // Restore the correct lock state icon + tooltip
            ApplyLockIconState();
        }

        private static Color GetStatusColor(StatusMode mode)
        {
            return mode switch
            {
                StatusMode.Success => Color.Green,
                StatusMode.Warning => Color.Goldenrod,
                StatusMode.Error => Color.Red,
                StatusMode.Information => Color.RoyalBlue,
                _ => SystemColors.ControlText
            };
        }

        // Click / hover handlers that respect _lockIconBlocked
        private void OnLockIconClick(object? s, EventArgs e)
        {
            if (_lockIconBlocked) return; // disabled during override
            if (_isLocked) UnlockSession();
            else LockSession();
        }

        private void LockIcon_MouseEnter(object? s, EventArgs e)
        {
            if (_lockIconBlocked)
            {
                Cursor.Current = Cursors.Default;
                _toolTip.Hide(this);
                return;
            }

            var screenPoint = _statusBar.PointToScreen(_lockIconLabel.Bounds.Location);
            _toolTip.Show(_lockIconLabel.ToolTipText, this, this.PointToClient(screenPoint), 3000);
            Cursor.Current = Cursors.Hand;
        }

        private void LockIcon_MouseLeave(object? s, EventArgs e)
        {
            _toolTip.Hide(this);
            Cursor.Current = Cursors.Default;
        }

        // fields
        private System.Windows.Forms.Timer? _statusTempTimer;
        private readonly List<ToolStripItem> _hiddenForTemp = new();
        private const string ReadyText = "Ready";
        public bool IsReady()
        {
            var lbl = _statusTextLabel;
            if (lbl == null || lbl.IsDisposed) return false;
            return string.Equals(lbl.Text?.Trim(), ReadyText, StringComparison.Ordinal);
        }
        public void SetStatusText(string? text = null, bool temporary = false, StatusMode mode = StatusMode.Normal)
        {
            // Clear any prior temp state + restore previously hidden items (even for non-temp statuses)
            ClearTempStatusUI();
            RestoreHiddenStatusItems();

            if (string.IsNullOrWhiteSpace(text))
            {
                _statusTextLabel.Text = ReadyText;
                _statusTextLabel.ForeColor = SystemColors.ControlText;
                _statusTextLabel.ToolTipText = ReadyText;
                EndStatusIconOverride(); // ensure we return to lock/unlock glyph
                return;
            }

            var color = GetStatusColor(mode);
            _statusTextLabel.Text = text;
            _statusTextLabel.ForeColor = color;
            _statusTextLabel.ToolTipText = text;

            // Manage status icon override based on mode
            if (mode == StatusMode.Normal) EndStatusIconOverride();
            else BeginOrUpdateStatusIconOverride(mode);

            // Always fit (temporary or not)
            FitForMessage(text);

            if (!temporary) return;

            // start/reset timer for temporary messages only
            _statusTempTimer = new System.Windows.Forms.Timer { Interval = 4000 };
            _statusTempTimer.Tick += (s, e) =>
            {
                _statusTempTimer!.Stop();
                _statusTempTimer!.Dispose();
                _statusTempTimer = null;

                RestoreHiddenStatusItems();                       // bring back right-side labels
                SetStatusText(ReadyText, false, StatusMode.Normal); // and end any icon override
            };
            _statusTempTimer.Start();
        }

        private void FitForMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;

            _statusBar.SuspendLayout();
            try
            {
                int avail = _statusBar.ClientSize.Width;

                // Width of everything except the spring label
                int others = _statusBar.Items.Cast<ToolStripItem>()
                    .Where(it => it != _statusTextLabel && it.Visible)
                    .Sum(it => it.Width);

                int need = TextRenderer.MeasureText(msg, _statusTextLabel.Font).Width
                           + _statusTextLabel.Padding.Horizontal + 8; // small padding

                int i = 0;
                while (others + need > avail && i < _hidePriority.Length)
                {
                    var it = _hidePriority[i++];
                    if (it.Visible)
                    {
                        it.Visible = false;
                        if (!_hiddenForTemp.Contains(it)) _hiddenForTemp.Add(it); // track for restore
                        others -= it.Width;
                    }
                }
            }
            finally
            {
                _statusBar.ResumeLayout(performLayout: true);
            }
        }

        private void ClearTempStatusUI()
        {
            if (_statusTempTimer != null)
            {
                _statusTempTimer.Stop();
                _statusTempTimer.Dispose();
                _statusTempTimer = null;
                RestoreHiddenStatusItems();
            }
        }

        private void RestoreHiddenStatusItems()
        {
            if (_hiddenForTemp.Count == 0) return;
            _statusBar.SuspendLayout();
            try
            {
                foreach (var it in _hiddenForTemp) it.Visible = true;
                _hiddenForTemp.Clear();
            }
            finally
            {
                _statusBar.ResumeLayout(performLayout: true);
            }
        }

        private int _lastCaretLine = -1;
        private int _lastCaretColumn = -1;

        private void UpdateCaretPositionIfChanged()
        {
            int index = textBox.SelectionStart;
            int line = textBox.GetLineFromCharIndex(index);
            int column = index - textBox.GetFirstCharIndexFromLine(line);

            if (line != _lastCaretLine || column != _lastCaretColumn)
            {
                _lastCaretLine = line;
                _lastCaretColumn = column;
                _positionLabel.Text = $"Ln {line + 1}, Col {column + 1}";
            }
        }

        private System.Windows.Forms.Timer _caretPollTimer;
        private int _lastCaretCharIndex = -1;

        private void StartCaretPolling()
        {
            _caretPollTimer = new System.Windows.Forms.Timer();
            _caretPollTimer.Interval = 100;
            _caretPollTimer.Tick += (s, e) =>
            {
                if (!textBox.Focused) return;

                int current = textBox.SelectionStart;
                if (current != _lastCaretCharIndex)
                {
                    _lastCaretCharIndex = current;
                    UpdateCaretPositionIfChanged();
                }
            };
            _caretPollTimer.Start();
        }

        internal void SetCipherLabelColorFromHint(byte[] hint)
        {
            // 0,0,0,0 should use the default, non-colored background
            if (hint == null || hint.Length != 4 || hint.SequenceEqual(new byte[4]))
            {
                _statusCipherLabel.BackColor = SystemColors.Control;
                _statusCipherLabel.ForeColor = SystemColors.ControlText;
                return;
            }

            // First three bytes = RGB
            int r = hint[0];
            int g = hint[1];
            int b = hint[2];

            // Optional: use 4th byte as intensity modifier (simple scaling)
            float intensityFactor = (hint[3] / 255f) * 0.5f + 0.75f; // scales to [0.75, 1.25]
            r = Math.Min(255, (int)(r * intensityFactor));
            g = Math.Min(255, (int)(g * intensityFactor));
            b = Math.Min(255, (int)(b * intensityFactor));

            Color background = Color.FromArgb(r, g, b);

            // Set label styling
            _statusCipherLabel.BackColor = background;

            // Choose readable text color (black or white) based on brightness
            int brightness = (r * 299 + g * 587 + b * 114) / 1000;
            _statusCipherLabel.ForeColor = brightness > 128 ? Color.Black : Color.White;
        }

        internal void SetZoomLabel(int percent)
        {
            _zoomLabel.Text = $"{percent}%";
        }
    }
}