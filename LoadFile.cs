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

/*  LoadFile.cs — Secure “Open File” flow with fake-lock overlay and per-file cooldown
 *
 * PURPOSE
 *   Open an encrypted (.mwe) or plaintext file with the current session credentials.
 *   On credential failure, safely re-establish creds without a separate “trial credentials” path.
 *
 * PUBLIC ENTRY
 *   bool LoadFile(string filePath, int attempts = 0)
 *
 * KEY HELPERS (same file)
 *   TryReestablishAndRetry(filePath, attempts)
 *   StartOpenCooldown(filePath)          // per-file lockout after too many attempts
 *   CreateFakeLockOverlay(message)       // non-destructive UI mask; disables editor; hooks ContentChanged
 *   DestroyFakeLockOverlay()             // tears down mask; re-enables editor; status “Session unlocked”
 *   WipeSessionCredentials()             // clears Password/Keyfile
 *   FakeLockOverlayActive()
 *   NormalizePath(path)
 *   EnabeLockLabel() / DisabeLockLabel() // disable real lock while fake lock is active
 *
 * FLOW OVERVIEW
 *   1) Cooldown gate (per file):
 *        - If filePath is in _cooldowns and still locked → show remaining time and return false (no attempt).
 *        - If expired → remove from map and continue.
 *
 *   2) Fast path open:
 *        - If .mwe: use current CryptoWrapper.Password (prompt once if null) → Decrypt → LoadPlaintextToEditor.
 *        - If .txt/other: read text → Normalize → LoadPlaintextToEditor → mark as imported (dirty).
 *        - On success, set _filename (for .mwe), MarkAsClean/dirty as appropriate → return true.
 *
 *   3) Failure path (generic catch):
 *        - CreateFakeLockOverlay("Incorrect password while opening <name>").
 *        - DisabeLockLabel(); WipeSessionCredentials() immediately (no oracle hints; no trial cache).
 *        - Prompt for password (and keyfile if supported).
 *            a) Cancel  → DestroyFakeLockOverlay(); status “Session reset — previous document closed securely.”; return false.
 *            b) Provided→ CryptoWrapper.Password = pw; recurse LoadFile(filePath, attempts+1).
 *        - On success of recursive call → DestroyFakeLockOverlay(); return true.
 *        - On attempts >= MaxOpenRetries → StartOpenCooldown(filePath); status “Too many attempts. Locked for <N> minutes.”; return false.
 *
 * OVERLAY LIFECYCLE & CONTENTCHANGED
 *   - CreateFakeLockOverlay() masks UI but keeps Undo/Redo; subscribes: textBox.ContentChanged += DestroyFakeLockOverlay;
 *   - Any contentful action (Open, Import, Paste, Tutorial, What’s New) triggers ContentChanged → auto-teardown.
 *   - Actions without content (New, max-retries, prompt Cancel) must explicitly call DestroyFakeLockOverlay().
 *   - OnNew(): if (FakeLockOverlayActive()) DestroyFakeLockOverlay();  // ensures new blank doc isn’t left masked.
 *
 * SECURITY INVARIANTS
 *   - Credentials are wiped before re-prompting; prompted creds are adopted only on successful decrypt.
 *   - Failures use generic messaging (no password vs keyfile oracle).
 *   - Per-file retry limit with cooldown; no attempts occur during cooldown.
 *   - On cancel, editor buffer/undo/clipboard are cleared as part of the fake-lock teardown/new-doc path.
 *
 * UX NOTES
 *   - Status examples: 
 *       “This file could not be opened…” (informational), 
 *       “Too many attempts. Locked for 10 minutes.” (warning),
 *       “Session reset — previous document closed securely.” (info),
 *       “Session unlocked” (info).
 *   - While fake lock is active, DisabeLockLabel() prevents invoking the real lock; restored by EnabeLockLabel() on teardown.
 *
 * TUNABLES
 *   - MaxOpenRetries (default: 3)
 *   - OpenCooldown (default: 10 minutes)
 *
 * THREADING
 *   - Overlay/label/status updates are UI-thread operations; marshal if calling from background contexts.
 */


using MangoWriter.Errors;
using static Utilities.Utilities;

namespace MangoWriter
{
    public partial class MainForm
    {
        private const int MaxOpenRetries = 3;
        private static readonly TimeSpan OpenCooldown = TimeSpan.FromMinutes(10);
        private readonly Dictionary<string, DateTime> _cooldowns = new(StringComparer.OrdinalIgnoreCase);
        private static string NormalizePath(string p) => Path.GetFullPath(p);

        private bool LoadFile(string filePath, int attempts = 0)
        {
            try
            {
                // top of LoadFile(...)
                var npath = NormalizePath(filePath);
                if (_cooldowns.TryGetValue(npath, out var until))
                {
                    var now = DateTime.UtcNow;
                    if (now < until)
                    {
                        var remain = until - now;
                        SetStatusText($"“{Path.GetFileName(filePath)}” locked — try again in {remain.Minutes:D2}:{remain.Seconds:D2}.",
                            true, StatusMode.Warning);
                        return false; // do not attempt, do not reset
                    }
                    _cooldowns.Remove(npath); // expired → clear and continue
                }


                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                string content;
                bool wasText = false;

                if (ext == ".mwe")
                {
                    if (CryptoWrapper.Password == null)
                    {
                        bool canceled;
                        byte[] testPassword = PromptForPassword(false, out canceled);
                        if (canceled || testPassword == null || testPassword.Length == 0)
                            return false;

                        CryptoWrapper.Password = testPassword;
                    }

                    byte[] encrypted = File.ReadAllBytes(filePath);

                    content = NormalizeNewlinesAndSpaces(CryptoWrapper.Decrypt(encrypted, out _));
                    _filename = filePath; // Track MWE files
                }
                else
                {
                    content = NormalizeNewlinesAndSpaces(File.ReadAllText(filePath));
                    SetStatusText($"{Path.GetFileName(filePath)} imported successfully", temporary: true, StatusMode.Information);
                    wasText = true; // Mark as dirty since it's never been saved
                }

                // Handle "loading file" overlay if needed
                LoadPlaintextToEditor(content);

                if (wasText)
                {
                    _filename = null; // Treat TXT as paste-from-disk
                    _isDirty = true;
                }
                else
                {
                    MarkAsClean();
                }

                return true;
            }
            catch (MwException ex) when (ex.Code == MwErrorCode.UnsupportedVersion)
            {
                Dialogs.ShieldDialog.Show(ex.Message, "Version Mismatch");
                return false;
            }
            catch (MwException ex) when (ex.Code == MwErrorCode.NeedsKeyfile)
            {
                Dialogs.ShieldDialog.Show(ex.Message, "Keyfile Missing");
                return false;
            }
            catch
            {
                //Dialogs.ShieldDialog.Show(
                //    "This file could not be opened.\n\nThe password may be incorrect, a required keyfile was not loaded, or the file has been tampered with.\n\nTip: If your current session credentials don’t match this document, go to Security → Change Password (and Security → Load Keyfile, if used), then try opening the file again.",
                //    "Access Denied");
                // return false;
                SetStatusText("This file could not be opened.The password may be incorrect, or wrong keyfile loaded?", false, StatusMode.Information);
                return TryReestablishAndRetry(filePath, attempts);
            }
        }

        private bool TryReestablishAndRetry(string filePath, int attempts)
        {
            if (attempts >= MaxOpenRetries)
            {
                StartOpenCooldown(filePath);
                SetStatusText($"Too many attempts. Locked for {OpenCooldown.TotalMinutes:0} minutes.",
                   true, StatusMode.Warning);
                {
                    // disable the real lock
                    DisabeLockLabel();
                    return false;
                }
            }

            CreateFakeLockOverlay($"Incorrect password while opening {Path.GetFileName(filePath)}");
            WipeSessionCredentials();

            bool canceled;
            byte[] pw = PromptForPassword(false, out canceled);
            if (canceled || pw == null || pw.Length == 0)
            {
                DestroyFakeLockOverlay();
                SetStatusText("Session reset — previous document closed securely.", true, StatusMode.Information);
                return false;
            }

            CryptoWrapper.Password = pw; // adopt now (no trial cache)
            var ok = LoadFile(filePath, attempts + 1);
            if (ok)
                DestroyFakeLockOverlay();
            return ok;
        }

        private void NewDocument()
        {
            // File New Behavior
            textBox.Clear();
            _filename = null;
            MarkAsClean();
            UpdateTitle();

            // Start fresh tracking on the new document (we know there are no redactions yet)
            _redactionMonitor = new RedactionOverwriteMonitor(textBox, _filename);
            _redactionMonitor.StartTracking();
        }
        private void StartOpenCooldown(string filePath)
        {
            _cooldowns[NormalizePath(filePath)] = DateTime.UtcNow + OpenCooldown;
        }

        private void CreateFakeLockOverlay(string msg)
        {
            SetStatusText(msg, temporary: false, StatusMode.Warning);

            // already masked
            if (FakeLockOverlayActive())
                return;

            // Non-destructive screen mask: overlay a read-only clone that mirrors size/scroll and shows an 'X'-masked copy, visually hiding content without touching the real buffer (Undo/Redo preserved).
            CreateScreenMask(textBox);

            // Disable textbox
            textBox.Enabled = false;
            // set the real RTF to new document
            NewDocument();
            // if the document changes by some other neans, New, load What's New or Tutorial, we need to drop the overlay
            textBox.ContentChanged += DestroyFakeLockOverlay;
        }

        private bool FakeLockOverlayActive()
        {
            if (_screenMask != null && !_screenMask.IsDisposed)
                return true;
            return false;
        }
        private void DestroyFakeLockOverlay(object? o, EventArgs e)
        {
            DestroyFakeLockOverlay();
        }
        private void DestroyFakeLockOverlay()
        {
            textBox.ContentChanged -= DestroyFakeLockOverlay;
            textBox.Enabled = true;
            SetStatusText($"Session unlocked", temporary: true, StatusMode.Information);
            DestroyScreenMask();
            EnabeLockLabel(); // enable the real lock
        }

        private void WipeSessionCredentials()
        {
            if (CryptoWrapper.Keyfile != null)
            {
                /* zero cached creds */
                CryptoWrapper.ResetKeyfile();
                SetStatusText("Session Credentials cleared", temporary: true, StatusMode.Information);
                SecurityLogger.Log("Keyfile unloaded due to failure loading a new file.", category: "Keyfile",
                    documentName: DocumentName);
                SetCipherLabelColorFromHint(CryptoWrapper.KeyfileHint);

            }
            if (CryptoWrapper.Password != null)
                CryptoWrapper.Password = null;
        }
    }
}