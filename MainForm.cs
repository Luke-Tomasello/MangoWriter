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

namespace MangoWriter
{
    using System;
    using System.Drawing;
    using System.Drawing.Printing;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;
    using Utilities;
    using static MangoWriter.Dialogs;

    public partial class MainForm : Form, IEditorContext
    {
        #region Data
        private MangoTextBox textBox;
        private PrintDocument printDocument;
        private LineNumberPanel lineNumberPanel;
        private SplitContainer splitContainer;

        public static event Action DoFinalKeyUpdate;

        private string _filename = null;
        private bool _isDirty = false;
        private int _cleanHash;
        public string DocumentName => Path.GetFileName(_filename) ?? "Untitled";
        private ZoomManager zoomManager;
        // P/Invoke for NetUserGetLocalGroups
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int NetUserGetLocalGroups(
            string serverName,
            string username,
            int level,
            int flags,
            out IntPtr bufPtr,
            int prefMaxLen,
            out int entriesRead,
            out int totalEntries);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct LOCALGROUP_USERS_INFO_0
        {
            public IntPtr lgrui0_name;
        }

        private const int LG_INCLUDE_INDIRECT = 0x1;
        private const int MAX_PREFERRED_LENGTH = -1;
        private const int MAX_RECENT_FILES = 5; // Limit recent files list
        #endregion Data

        public MainForm()
        {
            Text = "MangoWriter";
            Width = 800;
            Height = 600;

            InitializeMenus();

            Font defaultFont = FontHelper.LoadFontFromConfig("DefaultFont", new Font("Segoe UI", 14.25f));

            textBox = new MangoTextBox()
            {
                Multiline = true,
                Dock = DockStyle.Fill,

                // One-time init to pair with EnableWrap(...):
                //  - Leave WordWrap fixed; we toggle wrap via EM_SETTARGETDEVICE in EnableWrap()
                //  - ForcedBoth ensures a horizontal scrollbar is available when wrap is off
                WordWrap = false,                                   // set once; do not flip at runtime
                ScrollBars = RichTextBoxScrollBars.ForcedBoth,      // WS_HSCROLL + ES_DISABLENOSCROLL

                Font = defaultFont,
                DetectUrls = false,
                EnableAutoDragDrop = false,

                AcceptsTab = true,

                // We'll attach our ContextMenuStrip explicitly (don’t rely on RichEdit’s default)
                ContextMenuStrip = null,

                HideSelection = false
            };

            // Start fresh tracking on the new document (we know there are no redactions yet)
            _redactionMonitor = new RedactionOverwriteMonitor(textBox, null);
            _redactionMonitor.StartTracking();

            // initialize the context menu strip
            InitContextMenuStrip();

            // Initialize ZoomManager after textBox exists
            zoomManager = new ZoomManager(textBox, defaultFont);

            splitContainer = new SplitContainer()
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                IsSplitterFixed = true,
                SplitterWidth = 1 // You can try 0, but 1 is safer
            };

            lineNumberPanel = new LineNumberPanel(textBox)
            {
                Dock = DockStyle.Fill,
                Visible = false
            };

            splitContainer.Panel1.Controls.Add(lineNumberPanel);
            splitContainer.Panel2.Controls.Add(textBox);

            // Set initial width for splitter
            lineNumberPanel.UpdateWidth();
            splitContainer.SplitterDistance = lineNumberPanel.Width;

            //// Prevent user from resizing the panel
            splitContainer.Panel1MinSize = lineNumberPanel.Width;
            splitContainer.Panel2MinSize = splitContainer.Width - lineNumberPanel.Width;

            Controls.Add(splitContainer);

            Controls.Add(menuStrip);
            MainMenuStrip = menuStrip;

            // Load line numbers state
            showLineNumbersMenuItem.Checked = bool.TryParse(AppSettings.Get("ShowLineNumbers", SaveLocation.User), out bool show) && show;
            splitContainer.Panel1Collapsed = !showLineNumbersMenuItem.Checked;
            lineNumberPanel.Visible = showLineNumbersMenuItem.Checked;

            textBox.ContentChanged += (s, e) =>
            {
                // 🔍 Compare current content hash to clean baseline to determine if document is dirty
                _isDirty = textBox.Text.GetHashCode() != _cleanHash;

                // 🎯 Reflect dirty state in window title or status bar
                UpdateTitle();
            };
            textBox.ZoomInRequested += OnZoomIn;
            textBox.ZoomOutRequested += OnZoomOut;
            textBox.ZoomResetRequested += OnZoomReset;

            #region FinalKey Update Sequence
            /*
             * FinalKey Update Sequence — Why This Is Structured This Way
             * -----------------------------------------------------------
             * This trio of event handlers manages credential updates (e.g., password or keyfile changes)
             * and ensures the UI reflects the key derivation process without blocking or freezing.
             *
             * ✅ Intent:
             *  - Visually signal that sensitive key material is being derived (ShowWaitingOverlay).
             *  - Perform the expensive or state-critical work (DoUpdateFinalKey) *after* the overlay is visible.
             *  - Hide the overlay once the update is complete (HideWaitingOverlay).
             *
             * ⚠️ Why it's done this way:
             *  - WinForms is single-threaded: if we call DoUpdateFinalKey() immediately,
             *    the UI never has a chance to render the overlay before locking up.
             *  - This structure uses BeginInvoke to defer key derivation until the overlay is shown.
             *  - This avoids use of async/await or Task.Run, which are error-prone in WinForms,
             *    especially when called from sync UI event handlers like OnPaste or OnCut.
             *
             * 🧩 Sequence Summary:
             * 1. FinalKeyUpdating → BeginInvoke → Show overlay → fire DoFinalKeyUpdate event
             * 2. DoFinalKeyUpdate → BeginInvoke → Perform actual CryptoWrapper.DoUpdateFinalKey()
             * 3. FinalKeyUpdated  → BeginInvoke → Hide overlay and restore UI
             *
             * This flow ensures the user sees a responsive UI, avoids crashes or race conditions,
             * and maintains deterministic control over when key material is updated.
             */
            CryptoWrapper.FinalKeyUpdating += () =>
            {
                BeginInvoke(() =>
                {
                    ShowWaitingOverlay(_isExiting ? "Clearing your credentials..." : "Securing your credentials...");
                    DoFinalKeyUpdate?.Invoke();
                });
            };

            DoFinalKeyUpdate += () =>
            {
                BeginInvoke(() =>
                {
                    CryptoWrapper.DoUpdateFinalKey();
                });
            };

            CryptoWrapper.FinalKeyUpdated += () =>
            {
                BeginInvoke(() => HideWaitingOverlay("Credentials secured"));
            };
            #endregion FinalKey Update Sequence

            #region Show Tutorial or What's New
            this.Shown += (s, e) =>
            {
                if (_cliArgs || WhatsNewManager.HasSeenWhatsNew(out bool firstRun))
                    return;

                BeginInvoke(firstRun ? (Action)LoadTutorial : LoadWhatsNew);
                WhatsNewManager.SetHasSeenWhatsNew();
            };
            #endregion Show Tutorial or What's New

            this.FormClosing += new FormClosingEventHandler(OnFormClosing);
            this.FormClosed += new FormClosedEventHandler(OnFormClosed);

            var asm = Assembly.GetExecutingAssembly();
            using Stream iconStream = asm.GetManifestResourceStream("MangoWriter.favicon.ico");
            this.Icon = new Icon(iconStream);

            printDocument = new PrintDocument();
            printDocument.PrintPage += PrintDocument_PrintPage;
            printDocument.BeginPrint += PrintDocument_BeginPrint;
            printDocument.EndPrint += PrintDocument_EndPrint;
            InitializeAutoSave();
            InitializeStatusBar();

            #region AutoBackup
            // Ensure the key exists once (default: false)
            if (AppSettings.Get("AutoBackup.Enabled", SaveLocation.User, null) is null)
                AppSettings.Set("AutoBackup.Enabled", "false", SaveLocation.User);

            // Read persisted value (pattern like your AutoLock sample)
            bool enabled = bool.TryParse(
                AppSettings.Get("AutoBackup.Enabled", SaveLocation.User, "false"),
                out var b) && b;

            // Bring AutoBackup online with current settings (no dialog)
            AutoBackup.Initialize(this);
            AutoBackup.RefreshState();
            #endregion AutoBackup

            UpdateTitle();
        }

        #region IEditorContext

        public bool HasCredentials() => CryptoWrapper.Password != null || CryptoWrapper.Keyfile != null;
        public bool IsLocked() => _isLocked || FakeLockOverlayActive();
        public string? GetText() => textBox?.Text;
        public string? GetFileName() => _filename;
        public bool IsStatusReady() => IsReady();
        public bool IsDirty() => _isDirty;
        public void PostToUI(Action a)
        {
            if (InvokeRequired) BeginInvoke(a); else a();
        }

        #endregion IEditorContext
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
#if DEBUG
            if (keyData == (Keys.Control | Keys.D))
            {
                try
                {
                    AppSettings.DeleteSettingsFile(SaveLocation.User);
                    AppSettings.DeleteSettingsFile(SaveLocation.Application);
                    MessageBox.Show("Settings files deleted (DEBUG).", "Debug Action", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error deleting settings files:\n" + ex.Message, "Debug Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }

                return true; // suppress further processing
            }

            if (keyData == (Keys.Control | Keys.Q))
            {
                //string className = RichEditDebugger.GetControlClassName(textBox);
                //MessageBox.Show($"RichTextBox window class: {className}", "RichEdit Debug Info",
                //    MessageBoxButtons.OK, MessageBoxIcon.Information);

                /*// Assuming: enum StatusMode { Normal, Success, Warning, Error, Information }
                   
                   private static readonly StatusMode[] _nonNormal =
                   {
                       StatusMode.Success,
                       StatusMode.Warning,
                       StatusMode.Error,
                       StatusMode.Information
                   };
                   
                   private static StatusMode GetRandomNonNormalStatus()
                   {
                       return _nonNormal[Random.Shared.Next(_nonNormal.Length)];
                   }
                   
                   // usage:
                   var mode = GetRandomNonNormalStatus();
                   */

                StatusMode[] _nonNormal =
                {
                    StatusMode.Success,
                    StatusMode.Warning,
                    StatusMode.Error,
                    StatusMode.Information
                };
                StatusMode mode = _nonNormal[Random.Shared.Next(_nonNormal.Length)];
                SetStatusText("Test message.", temporary: true, mode);
                return true;
            }
#endif

            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

#if DEBUG
    static class RichEditDebugger
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        public static string GetControlClassName(Control control)
        {
            if (control == null || !control.IsHandleCreated)
                return "(no handle)";

            var className = new StringBuilder(256);
            GetClassName(control.Handle, className, className.Capacity);
            return className.ToString();
        }
    }
#endif
}