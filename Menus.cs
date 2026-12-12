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
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace MangoWriter
{
    public partial class MainForm
    {
        private MenuStrip menuStrip;

        private ToolStripMenuItem fileMenu; // File Menu
        private ToolStripMenuItem newMenuItem;
        private ToolStripMenuItem openMenuItem;
        private ToolStripMenuItem saveMenuItem;
        private ToolStripMenuItem saveAsMenuItem;
        private ToolStripMenuItem exportMenuItem;
        private ToolStripMenuItem printMenuItem;
        private ToolStripMenuItem pageSetupMenuItem; // Added Page Setup menu item
        private ToolStripMenuItem printPreviewMenuItem;
        private ToolStripMenuItem exitMenuItem;
        private ToolStripMenuItem recentFilesFileMenuItem;

        private ToolStripMenuItem editMenu;     // Edit Menu
        private ToolStripMenuItem undoMenuItem;
        private ToolStripMenuItem redoMenuItem;
        private ToolStripMenuItem cutMenuItem;
        private ToolStripMenuItem copyMenuItem;
        private ToolStripMenuItem pasteMenuItem;
        private ToolStripMenuItem deleteMenuItem;
        private ToolStripMenuItem redactMenuItem;
        private ToolStripMenuItem redactionMenuItem;
        private ToolStripMenuItem findMenuItem;
        private ToolStripMenuItem findNextMenuItem;
        private ToolStripMenuItem findPreviousMenuItem;
        private ToolStripMenuItem replaceMenuItem;
        private ToolStripMenuItem goToMenuItem;
        private ToolStripMenuItem selectAllMenuItem;
        private ToolStripMenuItem timeDateMenuItem;

        private ToolStripMenuItem formatMenu;   // Format menu
        private ToolStripMenuItem wordWrapMenuItem;
        private ToolStripMenuItem fontMenuItem;

        private ToolStripMenuItem viewMenu;     // View menu
        private ToolStripMenuItem zoomInMenuItem;
        private ToolStripMenuItem zoomOutMenuItem;
        private ToolStripMenuItem restoreZoomMenuItem;
        private ToolStripMenuItem showLineNumbersMenuItem;

        private ToolStripMenuItem securityMenu; // Security menu
        private ToolStripMenuItem changePasswordMenuItem;
        private ToolStripMenuItem createKeyfileMenuItem;
        private ToolStripMenuItem loadKeyfileMenuItem;
        private ToolStripMenuItem unloadKeyfileMenuItem;
        private ToolStripMenuItem allowPlaintextClipboardMenuItem;
        private ToolStripMenuItem autoLockMenuItem;

        private ToolStripMenuItem adminMenu; // Admin menu
        private ToolStripMenuItem recentFilesAdminMenuItem;
        private ToolStripMenuItem autoBackupAdminMenuItem;

        private ToolStripMenuItem helpMenu;     // Help menu
        private ToolStripMenuItem tutorialMenuItem;
        private ToolStripMenuItem whatsNewMenuItem;
        private ToolStripMenuItem commandlineMenuItem;
        private ToolStripMenuItem supportMenuItem;
        private ToolStripMenuItem aboutMenuItem;

        public void InitializeMenus()
        {
            menuStrip = new MenuStrip();

            // File menu
            fileMenu = new ToolStripMenuItem("&File");
            newMenuItem = new ToolStripMenuItem("&New", null, OnNew);
            openMenuItem = new ToolStripMenuItem("&Open...", null, OnOpen);
            saveMenuItem = new ToolStripMenuItem("&Save", null, OnSave);
            saveAsMenuItem = new ToolStripMenuItem("Save &As...", null, OnSaveAs);
            exportMenuItem = new ToolStripMenuItem("&Export As...", null, OnExport);
            printMenuItem = new ToolStripMenuItem("&Print...", null, OnPrintClick) { ShortcutKeys = Keys.Control | Keys.P };
            pageSetupMenuItem = new ToolStripMenuItem("Page Set&up...", null, OnPageSetupClick); // Added Page Setup menu item
            printPreviewMenuItem = new ToolStripMenuItem("Print Pre&view...", null, OnPrintPreviewClick);
            exitMenuItem = new ToolStripMenuItem("E&xit", null, OnExit);

            fileMenu.DropDownItems.AddRange(new ToolStripItem[]
                {
                newMenuItem,
                openMenuItem,
                saveMenuItem,
                saveAsMenuItem,
                exportMenuItem,
                new ToolStripSeparator(),
                printMenuItem,
                pageSetupMenuItem, // Inserted after Print
                printPreviewMenuItem,
                new ToolStripSeparator(),
                exitMenuItem
        });

            recentFilesFileMenuItem = new ToolStripMenuItem("Recent &Files") { Enabled = false };
            fileMenu.DropDownItems.Insert(fileMenu.DropDownItems.Count - 1, recentFilesFileMenuItem);
            fileMenu.DropDownOpening += (s, e) =>
            {
                recentFilesFileMenuItem.Enabled = recentFilesAdminMenuItem.Checked;
                recentFilesFileMenuItem.DropDownItems.Clear();
                if (recentFilesAdminMenuItem.Checked)
                {
                    string recentFilesJson = AppSettings.Get("RecentFiles", SaveLocation.User);
                    var recentFiles = string.IsNullOrEmpty(recentFilesJson)
                        ? new List<string>()
                        : JsonSerializer.Deserialize<List<string>>(recentFilesJson);
                    int index = 1;
                    foreach (string file in recentFiles)
                    {
                        if (File.Exists(file)) // Only add existing files
                        {
                            string displayName = $"&{index} {Path.GetFileName(file)}";
                            var menuItem = new ToolStripMenuItem(displayName, null, OnRecentFileClicked) { Tag = file, ToolTipText = file };
                            recentFilesFileMenuItem.DropDownItems.Add(menuItem);
                            index++;
                        }
                    }
                    if (recentFilesFileMenuItem.DropDownItems.Count == 0)
                    {
                        recentFilesFileMenuItem.DropDownItems.Add(new ToolStripMenuItem("No recent files") { Enabled = false });
                    }
                }
                else
                {
                    recentFilesFileMenuItem.DropDownItems.Add(new ToolStripMenuItem("Tracking disabled") { Enabled = false });
                }
            };

            // Edit menu
            editMenu = new ToolStripMenuItem("&Edit");
            undoMenuItem = new ToolStripMenuItem("&Undo", null, OnUndo) { ShortcutKeys = Keys.Control | Keys.Z };
            redoMenuItem = new ToolStripMenuItem("&Redo", null, OnRedo) { ShortcutKeys = Keys.Control | Keys.Y };
            cutMenuItem = new ToolStripMenuItem("Cu&t", null, OnCut) { ShortcutKeys = Keys.Control | Keys.X };
            copyMenuItem = new ToolStripMenuItem("&Copy", null, OnCopy) { ShortcutKeys = Keys.Control | Keys.C };
            pasteMenuItem = new ToolStripMenuItem("&Paste", null, OnPaste) { ShortcutKeys = Keys.Control | Keys.V };
            deleteMenuItem = new ToolStripMenuItem("&Delete", null, OnDelete) { ShortcutKeys = Keys.Delete };
            redactMenuItem = new ToolStripMenuItem("&Redact", null, OnRedact) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.R };
            redactionMenuItem = new ToolStripMenuItem("&Redaction...", null, OnRedaction) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.R };
            findMenuItem = new ToolStripMenuItem("&Find...", null, OnFind) { ShortcutKeys = Keys.Control | Keys.F };
            findNextMenuItem = new ToolStripMenuItem("Find &Next", null, OnFindNext) { ShortcutKeys = Keys.F3 };
            findPreviousMenuItem = new ToolStripMenuItem("Find &Previous", null, OnFindPrevious) { ShortcutKeys = Keys.Shift | Keys.F3 };
            replaceMenuItem = new ToolStripMenuItem("&Replace...", null, OnReplace) { ShortcutKeys = Keys.Control | Keys.H };
            goToMenuItem = new ToolStripMenuItem("&Go To...", null, OnGoTo) { ShortcutKeys = Keys.Control | Keys.G };
            selectAllMenuItem = new ToolStripMenuItem("Select &All", null, OnSelectAll) { ShortcutKeys = Keys.Control | Keys.A };
            timeDateMenuItem = new ToolStripMenuItem("&Time/Date", null, OnTimeDate) { ShortcutKeys = Keys.F5 };

            editMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                undoMenuItem,
                redoMenuItem,
                new ToolStripSeparator(),
                cutMenuItem,
                copyMenuItem,
                pasteMenuItem,
                deleteMenuItem,
                new ToolStripSeparator(),
                redactMenuItem,
                redactionMenuItem,
                new ToolStripSeparator(),
                findMenuItem,
                findNextMenuItem,
                findPreviousMenuItem,
                replaceMenuItem,
                goToMenuItem,
                new ToolStripSeparator(),
                selectAllMenuItem,
                timeDateMenuItem
            });

            editMenu.DropDownOpening += (s, e) =>
            {
                undoMenuItem.Enabled = textBox.CanUndo;
                redoMenuItem.Enabled = textBox.CanRedo;
                cutMenuItem.Enabled = textBox.SelectionLength > 0;
                copyMenuItem.Enabled = textBox.SelectionLength > 0;
                deleteMenuItem.Enabled = textBox.SelectionLength > 0;
                redactMenuItem.Enabled = textBox.SelectionLength > 0;
                redactionMenuItem.Enabled = textBox.TextLength > 0;
                pasteMenuItem.Enabled = Clipboard.ContainsText() || Clipboard.ContainsData("MangoEncrypted");
                selectAllMenuItem.Enabled = textBox.TextLength > 0;
            };

            // Format menu
            formatMenu = new ToolStripMenuItem("F&ormat");
            wordWrapMenuItem = new ToolStripMenuItem("&Word Wrap", null, OnWordWrap) { CheckOnClick = true, Checked = false };
            fontMenuItem = new ToolStripMenuItem("&Font...", null, OnFont);
            formatMenu.DropDownItems.AddRange(new ToolStripItem[] { wordWrapMenuItem, fontMenuItem });

            // View menu (Zoom)
            viewMenu = new ToolStripMenuItem("&View");
            zoomInMenuItem = new ToolStripMenuItem("Zoom &In", null, OnZoomIn) { ShortcutKeys = Keys.Control | Keys.Add };
            zoomOutMenuItem = new ToolStripMenuItem("Zoom &Out", null, OnZoomOut) { ShortcutKeys = Keys.Control | Keys.Subtract };
            restoreZoomMenuItem = new ToolStripMenuItem("&Restore Default Zoom", null, OnZoomReset) { ShortcutKeys = Keys.Control | Keys.D0 };
            showLineNumbersMenuItem = new ToolStripMenuItem("&Line Numbers", null, OnShowLineNumbers) { CheckOnClick = true };

            viewMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                zoomInMenuItem,
                zoomOutMenuItem,
                restoreZoomMenuItem,
                new ToolStripSeparator(),
                showLineNumbersMenuItem
            });

            // Security menu
            securityMenu = new ToolStripMenuItem("&Security");
            changePasswordMenuItem = new ToolStripMenuItem("Change &Password...", null, OnChangePassword);
            createKeyfileMenuItem = new ToolStripMenuItem("&Create Keyfile...", null, OnCreateKeyfile);
            loadKeyfileMenuItem = new ToolStripMenuItem("&Load Keyfile...", null, OnLoadKeyfile);
            unloadKeyfileMenuItem = new ToolStripMenuItem("&Unload Keyfile...", null, OnUnloadKeyfile);
            allowPlaintextClipboardMenuItem = new ToolStripMenuItem("&Allow Plaintext Clipboard", null, OnAllowPlaintextClipboard)
            {
                CheckOnClick = false, // we control the check state explicitly
                Checked = false
            };
            autoLockMenuItem = new ToolStripMenuItem("Auto-&Lock…", null, OnAutoLock)
            {
                CheckOnClick = false, // we control the check state explicitly
                Checked = false
            };

            securityMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                changePasswordMenuItem,
                new ToolStripSeparator(),
                createKeyfileMenuItem,
                loadKeyfileMenuItem,
                unloadKeyfileMenuItem,
                new ToolStripSeparator(),
                allowPlaintextClipboardMenuItem,
                autoLockMenuItem
            });

            // Admin menu
            adminMenu = new ToolStripMenuItem("&Admin");
            recentFilesAdminMenuItem = new ToolStripMenuItem("Track &Recent Files", null, OnRecentFilesToggled)
            {
                CheckOnClick = true,
                Checked = bool.TryParse(AppSettings.Get("TrackRecentFiles", SaveLocation.User), out bool track) && track,
                Enabled = false,
                Image = bool.TryParse(AppSettings.Get("TrackRecentFiles", SaveLocation.User), out bool trackImage) && trackImage
                    ? Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("MangoWriter.Folder-teal-private.ico"))
                    : Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("MangoWriter.Folder-red-private.ico"))
            };
            autoBackupAdminMenuItem = new ToolStripMenuItem("Automatic &Backups", null, OnAutoBackupConfigureClick)
            {

            };
            adminMenu.DropDownItems.Add(recentFilesAdminMenuItem);
            adminMenu.DropDownItems.Add(autoBackupAdminMenuItem);
            adminMenu.DropDownOpening += (s, e) =>
            {
                bool isAdmin = false;
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    string username = identity.Name.Split('\\')[1]; // Get username without domain
                    IntPtr bufPtr;
                    int entriesRead, totalEntries;
                    int result = NetUserGetLocalGroups(null, username, 0, LG_INCLUDE_INDIRECT, out bufPtr, MAX_PREFERRED_LENGTH, out entriesRead, out totalEntries);
                    if (result == 0) // Success
                    {
                        try
                        {
                            IntPtr ptr = bufPtr;
                            for (int i = 0; i < entriesRead; i++)
                            {
                                var groupInfo = (LOCALGROUP_USERS_INFO_0)Marshal.PtrToStructure(ptr, typeof(LOCALGROUP_USERS_INFO_0));
                                string groupName = Marshal.PtrToStringUni(groupInfo.lgrui0_name);
                                if (groupName.Equals("Administrators", StringComparison.OrdinalIgnoreCase))
                                {
                                    isAdmin = true;
                                    break;
                                }
                                ptr = IntPtr.Add(ptr, Marshal.SizeOf(typeof(LOCALGROUP_USERS_INFO_0)));
                            }
                        }
                        finally
                        {
                            NetApiBufferFree(bufPtr);
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"NetUserGetLocalGroups failed with error code: {result}");
                    }
                }
                recentFilesAdminMenuItem.Enabled = isAdmin;
            };

            // Help menu
            helpMenu = new ToolStripMenuItem("&Help");
            tutorialMenuItem = new ToolStripMenuItem("&Tutorial...", null, OnTutorial);
            whatsNewMenuItem = new ToolStripMenuItem("&What's New...", null, OnWhatsNew);
            commandlineMenuItem = new ToolStripMenuItem("&Commandline...", null, OnCommandline);
            supportMenuItem = new ToolStripMenuItem("&Support MangoWriter...", null, OnSupport);
            aboutMenuItem = new ToolStripMenuItem("&About", null, OnAbout);
            helpMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                tutorialMenuItem,
                whatsNewMenuItem,
                commandlineMenuItem,
                new ToolStripSeparator(),
                supportMenuItem,
                new ToolStripSeparator(),
                aboutMenuItem,
            });

            menuStrip.Items.Add(fileMenu);
            menuStrip.Items.Add(editMenu);
            menuStrip.Items.Add(formatMenu);
            menuStrip.Items.Add(viewMenu);
            menuStrip.Items.Add(securityMenu);
            menuStrip.Items.Add(adminMenu);
            menuStrip.Items.Add(helpMenu);

            securityMenu.DropDownOpening += (s, e) =>
            {
                unloadKeyfileMenuItem.Enabled = CryptoWrapper.Keyfile != null;
            };
        }
    }
}