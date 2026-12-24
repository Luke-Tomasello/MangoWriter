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
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MangoWriter.Errors;
using MangoWriter.Printing;
using MangoWriter.Rendering;

namespace MangoWriter
{
    // Phase 3 editor shell: the Phase 2 menus/status/zoom/word-wrap plus encrypted (.mwe) open/save
    // through the Core CryptoWrapper. MangoWriter only ever *writes* encrypted .mwe: a plain .txt can be
    // opened (imported), but Save/Save As always produce a .mwe. Opening a .mwe prompts for the password
    // and keys the engine (retry on failure, prior key restored if abandoned); saving seals with the
    // session key, prompting to set one the first time. The session key is per-document — New and
    // opening a plain file clear it, so the next encrypted save asks for a fresh password. (Keyfiles,
    // change-password and recent/backup/session handling arrive in Phase 5.)
    public partial class MainWindow : Window, IEditorContext
    {
        private const double BaseFontSize = 14;

        private static readonly FilePickerFileType MangoFiles =
            new("MangoWriter documents") { Patterns = new[] { "*.mwe" } };
        private static readonly FilePickerFileType TextFiles =
            new("Text files") { Patterns = new[] { "*.txt" } };
        private static readonly FilePickerFileType AllFiles =
            new("All files") { Patterns = new[] { "*" } };
        private static readonly FilePickerFileType KeyFiles =
            new("MangoWriter keyfiles") { Patterns = new[] { "*.mwk" } };
        private static readonly FilePickerFileType ZipFiles =
            new("Encrypted Zip") { Patterns = new[] { "*.zip" } };
        private static readonly FilePickerFileType PdfFiles =
            new("PDF Document") { Patterns = new[] { "*.pdf" } };

        private MangoDocument _doc = MangoDocument.New();

        // The encrypted .mwe whose on-disk copy is still free of this session's redactions, so overwriting
        // it would permanently destroy un-redacted text. null = nothing to guard (a new / imported /
        // plaintext document, an already-redacted file opened as-is, or a path whose on-disk copy already
        // holds the redactions). Set when an encrypted document opens or is saved clean; cleared when we
        // write redactions to it. See the guard in SaveAsync.
        private string? _redactionOriginalPath;
        private bool _forceClose;
        private readonly CommandLineOptions? _startup;

        public MainWindow()
        {
            InitializeComponent();

            RestoreWindowBounds();

            Editor.Text = _doc.Text;
            Editor.TextChanged += OnEditorTextChanged;
            Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateStatus();

            Editor.WordWrap = UiSettings.WordWrap;
            WordWrapItem.IsChecked = Editor.WordWrap;

            Editor.ShowLineNumbers = UiSettings.ShowLineNumbers;
            LineNumbersItem.IsChecked = Editor.ShowLineNumbers;
            ApplySavedFontFamily();

            // Right-click editor menu (MWS parity): refresh item enabled-state each time it opens.
            EditorContextMenu.Opening += (_, _) => RefreshContextMenu();

            // Intercept the clipboard shortcuts at the editor (tunneling, so this fires before
            // AvaloniaEdit's built-in Copy/Cut/Paste) and route them through the encrypted-clipboard
            // model. We match the platform's own gestures, so Cmd+C/X/V work on macOS too.
            Editor.AddHandler(InputElement.KeyDownEvent, OnEditorClipboardKey, RoutingStrategies.Tunnel);
            // Find/Replace must also tunnel so they beat AvaloniaEdit's built-in search panel (which
            // claims Ctrl+F / F3). MangoWriter's own dialogs are the only search UI.
            Editor.AddHandler(InputElement.KeyDownEvent, OnEditorCommandKey, RoutingStrategies.Tunnel);
            TrackRecentFilesItem.IsChecked = UiSettings.TrackRecent;
            RebuildRecentMenu();
            SecurityMenu.SubmenuOpened += (_, _) => UpdateSecurityMenu();
            UpdateSecurityMenu();
            UpdateTitle();
            UpdateStatus();
            UpdateCipherPane();
            ApplyLockState(); // initial lock-icon glyph + tooltip (unlocked)
            ApplyZoom(UiSettings.FontSize);

            AutoBackup.Initialize(this); // reads settings; timer runs only if the user enabled it

            // Auto-lock: restore the persisted setting, reflect it in the menu, and reset the idle
            // clock on any top-level keyboard/pointer activity (tunneling + handledEventsToo so it
            // sees input regardless of focus or whether a child already handled it).
            AutoLockService.Initialize(() => !_isLocked, () => _ = AutoLockFireAsync());
            AutoLockItem.IsChecked = AutoLockService.IsEnabled;
            AddHandler(InputElement.KeyDownEvent, OnUserActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(InputElement.PointerMovedEvent, OnUserActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(InputElement.PointerPressedEvent, OnUserActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(InputElement.PointerWheelChangedEvent, OnUserActivity, RoutingStrategies.Tunnel, handledEventsToo: true);

            Opened += async (_, _) =>
            {
                EnsureOnScreen();
                await ApplyStartupOptionsAsync();
            };
        }

        // Command-line entry for the desktop shortcut: MangoWriter.exe <document> -k <keyfile>.
        // The keyfile (if any) is preloaded and the document opened once the window is shown.
        public MainWindow(CommandLineOptions? startup) : this() => _startup = startup;

        // Runs once from Opened, after the window is on screen. Preloads the -k keyfile first so the
        // document open finds a matching keyfile and only needs the password, then opens the document.
        private async Task ApplyStartupOptionsAsync()
        {
            var opts = _startup;
            if (opts is null) return;

            if (!string.IsNullOrEmpty(opts.KeyfilePath))
            {
                try
                {
                    CryptoWrapper.LoadKeyfile(opts.KeyfilePath);
                    UpdateCipherPane();
                    UpdateTitle(); // show the keyfile suffix even if no document opens
                }
                catch (Exception)
                {
                    SetStatus("Keyfile could not be loaded", StatusMode.Error, temporary: true);
                    await MessageDialog.ShowShieldAsync(this, "Keyfile Error",
                        "The specified keyfile could not be loaded.\n\nPlease check the file path and format.");
                    return; // without its keyfile, a keyfile-protected document cannot be opened
                }
            }

            if (string.IsNullOrEmpty(opts.DocumentPath))
                return;

            if (!File.Exists(opts.DocumentPath))
            {
                SetStatus("File not found", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "File Not Found",
                    $"The specified file could not be found:\n\n{opts.DocumentPath}");
                return;
            }

            if (MangoDocument.IsEncryptedPath(opts.DocumentPath))
                await OpenEncryptedAsync(opts.DocumentPath);
            else
                await ImportPlainAsync(opts.DocumentPath);
        }

        // ---------- document <-> editor sync ----------

        private void OnEditorTextChanged(object? sender, EventArgs e)
        {
            _doc.Text = Editor.Text;
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            // Reflect a loaded keyfile in the title, as MWS does: "Doc.mwe - MangoWriter (Doc.mwk)".
            string keySuffix = string.Empty;
            if (CryptoWrapper.KeyfileName is byte[] keyBytes && keyBytes.Length > 0)
            {
                try { keySuffix = $" ({Path.GetFileName(Encoding.UTF8.GetString(keyBytes))})"; }
                catch { keySuffix = " (Invalid Keyfile)"; }
            }
            Title = (_doc.IsDirty ? "*" : "") + _doc.DisplayName + " - MangoWriter" + keySuffix;
        }

        private void UpdateStatus()
        {
            var caret = Editor.TextArea.Caret;
            PositionText.Text = $"Ln {caret.Line}, Col {caret.Column}";
        }

        // ---------- busy overlay (ported from MWS ShowWaitingOverlay) ----------

        // Assigning text longer than this to the editor janks; show the overlay first (MWS threshold).
        private const int LargeTextThreshold = 150_000;

        private void ShowBusy(string prompt)
        {
            BusyText.Text = prompt;
            BusyOverlay.IsVisible = true;
        }

        private void HideBusy() => BusyOverlay.IsVisible = false;

        // Runs CPU-bound work off the UI thread behind the busy overlay (e.g. Argon2 key derivation),
        // so the overlay animates instead of the window freezing.
        private async Task RunBusyAsync(string prompt, Action work)
        {
            ShowBusy(prompt);
            try { await Task.Run(work); }
            finally { HideBusy(); }
        }

        // Assigns a (possibly large) string to the editor, showing the overlay first so a big document
        // reads as "Reading file..." rather than a frozen window during the assignment.
        private async Task SetEditorTextAsync(string text)
        {
            if (text.Length <= LargeTextThreshold)
            {
                Editor.Text = text;
                ResetEditorView();
                return;
            }
            ShowBusy("Reading file...");
            // Let the overlay lay out and paint before the blocking assignment.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Editor.Text = text;
            ResetEditorView();
            HideBusy();
        }

        // After loading a fresh document, return the view to the top. Without this the previous caret
        // offset (e.g. from Go To) carries over, and a shorter document scrolls to its end.
        private void ResetEditorView()
        {
            Editor.CaretOffset = 0;
            Editor.ScrollToLine(1);
            Editor.TextArea.Caret.BringCaretToView();
        }

        // ---------- status bar (colourised, icon'd, optionally self-clearing — ported from MWS) ----------

        public enum StatusMode { Normal, Information, Success, Warning, Error }

        private DispatcherTimer? _statusTimer;

        // Mode icons ported from MWS (Assets/*.16.png), loaded once; null-safe if an asset is missing.
        private static readonly Bitmap? IconSuccess = LoadStatusIcon("okay.16.png");
        private static readonly Bitmap? IconInformation = LoadStatusIcon("Info.16.png");
        private static readonly Bitmap? IconWarning = LoadStatusIcon("warning.16.png");
        private static readonly Bitmap? IconError = LoadStatusIcon("error.16.png");

        private static Bitmap? LoadStatusIcon(string name)
        {
            try { return new Bitmap(AssetLoader.Open(new Uri($"avares://MangoWriter/Assets/{name}"))); }
            catch { return null; }
        }

        // Text colour per mode (matches MWS GetStatusColor); Normal falls back to the theme default.
        private static IBrush StatusColor(StatusMode mode) => mode switch
        {
            StatusMode.Success => Brushes.Green,
            StatusMode.Information => Brushes.RoyalBlue,
            StatusMode.Warning => Brushes.Goldenrod,
            StatusMode.Error => Brushes.Red,
            _ => Brushes.Gray, // unused: Normal clears the brush instead
        };

        private static Bitmap? StatusIconFor(StatusMode mode) => mode switch
        {
            StatusMode.Success => IconSuccess,
            StatusMode.Information => IconInformation,
            StatusMode.Warning => IconWarning,
            StatusMode.Error => IconError,
            _ => null,
        };

        // Sets the status message with a mode colour and icon. temporary:true auto-reverts to "Ready"
        // after a few seconds (like MWS); the dirty title and cipher pane are unaffected.
        private void SetStatus(string message, StatusMode mode = StatusMode.Normal, bool temporary = false)
        {
            _statusTimer?.Stop();

            StatusText.Text = message;
            if (mode == StatusMode.Normal)
                StatusText.ClearValue(TextBlock.ForegroundProperty);
            else
                StatusText.Foreground = StatusColor(mode);

            var icon = StatusIconFor(mode);
            StatusIcon.Source = icon;
            StatusIcon.IsVisible = icon != null;

            if (temporary)
            {
                _statusTimer ??= CreateStatusTimer();
                _statusTimer.Start();
            }
        }

        private DispatcherTimer CreateStatusTimer()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                StatusText.Text = "Ready";
                StatusText.ClearValue(TextBlock.ForegroundProperty);
                StatusIcon.Source = null;
                StatusIcon.IsVisible = false;
            };
            return t;
        }

        // Cipher status pane: its background encodes the loaded keyfile as a per-keyfile colour derived
        // from the 4-byte KeyfileHint (neutral when no keyfile is loaded) - the keyfile-loaded cue,
        // ported from MWS (StatusBar.SetCipherLabelColorFromHint). Called whenever session credentials
        // change so the pane always reflects the keyfile the on-screen document is keyed with.
        private void UpdateCipherPane() => SetCipherLabelColorFromHint(CryptoWrapper.KeyfileHint);

        private void SetCipherLabelColorFromHint(byte[]? hint)
        {
            // All-zero (EmptyHint) or absent hint means no keyfile: neutral pane.
            if (hint == null || hint.Length != 4 || (hint[0] == 0 && hint[1] == 0 && hint[2] == 0 && hint[3] == 0))
            {
                CipherPane.Background = Brushes.Transparent;
                CipherText.ClearValue(TextBlock.ForegroundProperty); // revert to the theme default (a null brush paints nothing)
                return;
            }

            // First three bytes are the colour; the fourth scales intensity to [0.75, 1.25].
            int r = hint[0], g = hint[1], b = hint[2];
            float intensity = hint[3] / 255f * 0.5f + 0.75f;
            r = Math.Min(255, (int)(r * intensity));
            g = Math.Min(255, (int)(g * intensity));
            b = Math.Min(255, (int)(b * intensity));

            CipherPane.Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));

            // Readable text colour (black or white) by perceived brightness.
            int brightness = (r * 299 + g * 587 + b * 114) / 1000;
            CipherText.Foreground = brightness > 128 ? Brushes.Black : Brushes.White;
        }

        // ---------- File ----------

        private void OnNew(object? sender, RoutedEventArgs e) => _ = NewFlowAsync();
        private void OnOpen(object? sender, RoutedEventArgs e) => _ = OpenFlowAsync();
        private async void OnSave(object? sender, RoutedEventArgs e)
        {
            if (!await GuardHasContentAsync()) return;
            await SaveAsync();
        }

        private async void OnSaveAs(object? sender, RoutedEventArgs e)
        {
            if (!await GuardHasContentAsync()) return;
            await SaveAsAsync();
        }

        // Refuse to seal an empty document (MWS parity: "Nothing to Save"). Guards the Save / Save As
        // menu commands only; internal save paths (redaction copy, save-on-close) always have content.
        private async Task<bool> GuardHasContentAsync()
        {
            if (!string.IsNullOrEmpty(Editor.Text)) return true;
            SetStatus("There is no content to save", StatusMode.Information, temporary: true);
            await MessageDialog.ShowAsync(this, "Nothing to Save", "There is no content to save.", "OK");
            return false;
        }
        private void OnExport(object? sender, RoutedEventArgs e) => _ = ExportAsync();

        // Export As... egress (4b): the current editor text out to a plaintext .txt or a WinZip AES-256
        // encrypted .zip. The chosen file extension selects the format. (PDF is added alongside in 4b-2.)
        private async Task ExportAsync()
        {
            string content = Editor.Text ?? string.Empty;
            if (string.IsNullOrEmpty(content))
            {
                await MessageDialog.ShowAsync(this, "Nothing to Export", "There is no content to export.", "OK");
                SetStatus("Nothing to export", StatusMode.Information, temporary: true);
                return;
            }

            if (!await RequireExportGateAsync()) return;

            string baseName = _doc.DisplayName;
            if (string.IsNullOrWhiteSpace(baseName) || baseName == "Untitled")
                baseName = $"MangoWriter_{DateTime.Now:yyyyMMdd_HHmmss}";

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export As",
                DefaultExtension = "txt",
                SuggestedFileName = baseName,
                FileTypeChoices = new[] { PdfFiles, TextFiles, ZipFiles },
            });
            if (file is null)
            {
                SecurityLogger.Log("Export dialog canceled.", "Export", _doc.DisplayName);
                SetStatus("Export canceled", StatusMode.Information, temporary: true);
                return;
            }

            string? path = file.TryGetLocalPath();
            if (path is null) return;
            string ext = Path.GetExtension(path).ToLowerInvariant();

            try
            {
                if (ext == ".zip")
                {
                    await ExportEncryptedZipAsync(path, content);
                }
                else if (ext == ".pdf")
                {
                    byte[] pdfBytes = SkiaPdfRenderer.RenderPdf(content, CurrentPageLayout(), _doc.DisplayName);
                    File.WriteAllBytes(path, pdfBytes);
                    SecurityLogger.Log($"Exported as PDF to {path}", "Export", _doc.DisplayName);
                    SetStatus("Exported as PDF", StatusMode.Success, temporary: true);
                }
                else
                {
                    if (ext != ".txt") path += ".txt"; // default/enforce plaintext extension
                    ExportService.ExportPlainText(path, content);
                    SecurityLogger.Log($"Exported as plaintext to {path}", "Export", _doc.DisplayName);
                    SetStatus("Exported as plaintext", StatusMode.Success, temporary: true);
                }
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Export error: {ex.Message}", "Export", _doc.DisplayName);
                SetStatus("Export failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Export Error", $"Failed to export file: {ex.Message}");
            }
        }

        // The encrypted-zip branch: prompt for a NEW password (confirmed), require it be non-empty and
        // different from the document's own password (secure separation, MWS parity), then write the zip.
        private async Task ExportEncryptedZipAsync(string path, string content)
        {
            string? zipPassword = await PasswordDialog.ShowAsync(
                this, "Export password",
                "Enter a password for the exported ZIP file. For secure separation it must differ from this document's password.",
                requireConfirm: true);
            if (zipPassword is null)
            {
                SecurityLogger.Log("Export canceled by user at ZIP password prompt.", "Export", _doc.DisplayName);
                SetStatus("Export canceled", StatusMode.Information, temporary: true);
                return;
            }
            if (zipPassword.Length == 0)
            {
                await MessageDialog.ShowAsync(this, "Export Aborted", "Password cannot be empty.", "OK");
                SecurityLogger.Log("Export aborted — empty ZIP password entered.", "Export", _doc.DisplayName);
                SetStatus("Export aborted", StatusMode.Warning, temporary: true);
                return;
            }
            if (CryptoWrapper.HasPassword && CryptoWrapper.Password is byte[] sessionPw &&
                sessionPw.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(zipPassword)))
            {
                await MessageDialog.ShowAsync(this, "Password Reuse Not Allowed",
                    "Please choose a password different from this document's password. This is required for secure export separation.", "OK");
                SecurityLogger.Log("Export aborted — user attempted to reuse session password.", "Export", _doc.DisplayName);
                SetStatus("Export aborted", StatusMode.Warning, temporary: true);
                return;
            }

            string entryName = _doc.DisplayName;
            if (string.IsNullOrWhiteSpace(entryName) || entryName == "Untitled") entryName = "document";
            entryName += ".txt";

            ExportService.ExportEncryptedZip(path, entryName, content, zipPassword);
            SecurityLogger.Log($"Exported as encrypted ZIP to {path}", "Export", _doc.DisplayName);
            SetStatus("Exported as encrypted ZIP", StatusMode.Success, temporary: true);
        }

        // File -> Page Setup. Edits the persisted margins + header/footer that drive the shared layout.
        private async void OnPageSetup(object? sender, RoutedEventArgs e)
        {
            if (await PageSetupDialog.ShowAsync(this))
                SetStatus("Page setup updated", StatusMode.Information, temporary: true);
        }

        // Build the shared page layout from persisted Page Setup values (margins stored in inches,
        // converted to PDF points). Used by PDF export today and by Print/Preview in later 4d slices.
        private static PageLayout CurrentPageLayout() => new()
        {
            MarginLeft = PageLayout.InchesToPoints(UiSettings.PageMarginLeftInches),
            MarginRight = PageLayout.InchesToPoints(UiSettings.PageMarginRightInches),
            MarginTop = PageLayout.InchesToPoints(UiSettings.PageMarginTopInches),
            MarginBottom = PageLayout.InchesToPoints(UiSettings.PageMarginBottomInches),
            Header = UiSettings.PageHeader,
            Footer = UiSettings.PageFooter,
        };

        // File -> Print. Gated like egress (password re-verify when keyed), then dispatches the job:
        // on Windows a printer is chosen in PrinterPickerDialog and rasterized pages go via PrintDocument;
        // on Linux/macOS the rendered PDF is piped to `lp` (no temp file). Prints the live editor buffer.
        private async void OnPrint(object? sender, RoutedEventArgs e)
        {
            string content = Editor.Text ?? string.Empty;
            if (content.Length == 0)
            {
                await MessageDialog.ShowAsync(this, "Nothing to Print", "There is no content to print.", "OK");
                SetStatus("Nothing to print", StatusMode.Information, temporary: true);
                return;
            }
            if (!await RequirePrintGateAsync("Print")) return;

            try
            {
                string? target = await PrintService.PrintAsync(this, content, CurrentPageLayout(), _doc.DisplayName);
                if (target is null)
                {
                    SetStatus("Print canceled", StatusMode.Information, temporary: true);
                }
                else
                {
                    SecurityLogger.Log($"Printed to {target}.", "Print", _doc.DisplayName);
                    SetStatus($"Sent to {target}", StatusMode.Success, temporary: true);
                }
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Print error: {ex.Message}", "Print", _doc.DisplayName);
                SetStatus("Print failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Print Error", ex.Message);
            }
        }

        // File -> Print Preview. Gated like egress (password re-verify when keyed), then opens the in-app
        // preview of the paginated pages. Operates on the current editor text (MWS previews the live buffer).
        private async void OnPrintPreview(object? sender, RoutedEventArgs e)
        {
            string content = Editor.Text ?? string.Empty;
            if (content.Length == 0)
            {
                await MessageDialog.ShowAsync(this, "Nothing to Preview", "There is no content to preview.", "OK");
                SetStatus("Nothing to preview", StatusMode.Information, temporary: true);
                return;
            }
            if (!await RequirePrintGateAsync("Print Preview")) return;
            await PrintPreviewDialog.ShowAsync(this, content, CurrentPageLayout(), _doc.DisplayName);
        }

        // Print/Preview egress gate (MWS RequirePasswordGate parity, saveDirty=true): rendering decrypts
        // the document to screen/printer, so (1) block until the document is saved — what prints must match
        // the persisted, protected state, same as Export; (2) if it isn't keyed yet, prompt to SET a
        // password (keying it) before any content leaves — matching MWS and the encrypted-clipboard copy
        // path, so Print is never an un-gated exfiltration route; (3) otherwise re-verify the password.
        private async Task<bool> RequirePrintGateAsync(string action)
        {
            SecurityLogger.Log($"{action} initiated.", "Print", _doc.DisplayName);

            _doc.Text = Editor.Text; // sync so IsDirty reflects the editor
            if (_doc.IsDirty)
            {
                await MessageDialog.ShowAsync(this, "Unsaved Changes", "Please save your changes first.", "OK");
                SecurityLogger.Log($"{action} aborted — unsaved changes present.", "Print", _doc.DisplayName);
                SetStatus("Save before printing", StatusMode.Warning, temporary: true);
                return false;
            }

            if (!CryptoWrapper.HasPassword) return await EnsureKeyedAsync();

            string? entered = await PasswordDialog.ShowAsync(this, "Verify password",
                $"{action} renders this document's contents. Enter the document password to continue.",
                requireConfirm: false);
            if (entered is null)
            {
                SecurityLogger.Log($"{action} canceled at password prompt.", "Print", _doc.DisplayName);
                SetStatus($"{action} canceled", StatusMode.Information, temporary: true);
                return false;
            }
            if (entered.Length == 0 ||
                !Encoding.UTF8.GetBytes(entered).AsSpan().SequenceEqual(CryptoWrapper.Password))
            {
                await MessageDialog.ShowAsync(this, "Authentication Failed", "Incorrect password.", "OK");
                SecurityLogger.Log($"{action} aborted — incorrect password.", "Print", _doc.DisplayName);
                SetStatus($"{action} aborted — incorrect password", StatusMode.Error, temporary: true);
                return false;
            }
            return true;
        }

        // Egress guard (MWS RequirePasswordGate parity): exporting writes DECRYPTED content outside the
        // encrypted .mwe, so first require the document be saved (so the export matches a persisted state),
        // then require the user to re-enter the document password. Verified against the live session key.
        private async Task<bool> RequireExportGateAsync()
        {
            SecurityLogger.Log("Export initiated.", "Export", _doc.DisplayName);

            _doc.Text = Editor.Text; // sync so IsDirty reflects the editor
            if (_doc.IsDirty)
            {
                await MessageDialog.ShowAsync(this, "Unsaved Changes",
                    "Please save your changes before exporting.", "OK");
                SecurityLogger.Log("Export aborted — unsaved changes present.", "Export", _doc.DisplayName);
                SetStatus("Save before exporting", StatusMode.Warning, temporary: true);
                return false;
            }

            if (!CryptoWrapper.HasPassword)
            {
                // A saved MangoWriter document always carries a password; with none there is nothing sealed
                // to verify against, so treat it as save-first rather than waving the export through.
                await MessageDialog.ShowAsync(this, "Save Required",
                    "Save this document before exporting.", "OK");
                SetStatus("Save before exporting", StatusMode.Warning, temporary: true);
                return false;
            }

            string? entered = await PasswordDialog.ShowAsync(
                this, "Verify password",
                "Exporting writes this document's contents outside its encrypted file. Enter the document password to continue.",
                requireConfirm: false);
            if (entered is null)
            {
                SecurityLogger.Log("Export canceled by user at password prompt.", "Export", _doc.DisplayName);
                SetStatus("Export canceled", StatusMode.Information, temporary: true);
                return false;
            }
            if (entered.Length == 0 ||
                !Encoding.UTF8.GetBytes(entered).AsSpan().SequenceEqual(CryptoWrapper.Password))
            {
                await MessageDialog.ShowAsync(this, "Authentication Failed", "Incorrect password.", "OK");
                SecurityLogger.Log("Export aborted — incorrect password.", "Export", _doc.DisplayName);
                SetStatus("Export aborted — incorrect password", StatusMode.Error, temporary: true);
                return false;
            }
            return true;
        }
        private void OnExit(object? sender, RoutedEventArgs e) => Close();

        private async Task NewFlowAsync()
        {
            if (!await ConfirmDiscardAsync()) return;
            _doc = MangoDocument.New();
            ClearSessionKey();
            UpdateCipherPane();
            Editor.Text = _doc.Text;
            ResetEditorView();
            _redactionOriginalPath = null;
            UpdateTitle();
            SetStatus("New document", StatusMode.Information, temporary: true);
        }

        private async Task OpenFlowAsync()
        {
            if (!await ConfirmDiscardAsync()) return;

            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open",
                AllowMultiple = false,
                FileTypeFilter = new[] { MangoFiles, TextFiles, AllFiles },
            });
            if (files.Count == 0) return;

            string? path = files[0].TryGetLocalPath();
            if (path is null) return;

            if (MangoDocument.IsEncryptedPath(path))
                await OpenEncryptedAsync(path);
            else
                await ImportPlainAsync(path);
        }

        // A plain .txt is imported, not opened: its text loads into a fresh, dirty, Untitled document
        // (title shows *Untitled) that can only be persisted as a new encrypted .mwe.
        private async Task ImportPlainAsync(string path)
        {
            try
            {
                _doc = MangoDocument.ImportPlainText(path);
                ClearSessionKey(); // imported text has no password until its first encrypted save
                UpdateCipherPane();
                await SetEditorTextAsync(_doc.Text); // busy overlay for a large import
                UpdateTitle();
                SetStatus($"Imported {Path.GetFileName(path)}", StatusMode.Information, temporary: true);
            }
            catch (Exception ex)
            {
                SetStatus("Import failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Open failed", ex.Message);
            }
        }

        // Brute-force open defense (ported from MWS LoadFile): after a document rejects the password
        // MaxOpenRetries times, that file is locked out for OpenCooldown. The map is in-memory only, so
        // (like MWS) a lockout clears on restart. Keyed by full path, case-insensitive.
        private const int MaxOpenRetries = 3;
        private static readonly TimeSpan OpenCooldown = TimeSpan.FromMinutes(10);
        private readonly System.Collections.Generic.Dictionary<string, DateTime> _openCooldowns =
            new(StringComparer.OrdinalIgnoreCase);

        private async Task OpenEncryptedAsync(string path)
        {
            string name = Path.GetFileName(path);

            // Open throttle: refuse while this file is in its cooldown window; clear an expired one.
            string npath;
            try { npath = Path.GetFullPath(path); } catch { npath = path; }
            if (_openCooldowns.TryGetValue(npath, out var until))
            {
                var now = DateTime.UtcNow;
                if (now < until)
                {
                    var remain = until - now;
                    SetStatus($"“{name}” locked — try again in {remain.Minutes:D2}:{remain.Seconds:D2}.",
                        StatusMode.Warning, temporary: true);
                    return;
                }
                _openCooldowns.Remove(npath);
            }

            // Peek the header: does this document require a keyfile? Read the blob once so we can also
            // test whether an already-loaded keyfile is the one this document was sealed with.
            bool needsKeyfile = MangoDocument.NeedsKeyfile(path);
            byte[] blob;
            try
            {
                blob = File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                SetStatus("Open failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Open failed", ex.Message);
                return;
            }

            // Snapshot current credentials: a failed or cancelled open must not leave the engine keyed
            // for the document that stays on screen.
            var previous = SnapshotCreds();

            int failures = 0;
            while (true)
            {
                // Never carry a password across documents (MW2's per-document rule).
                CryptoWrapper.Password = null!;

                if (needsKeyfile)
                {
                    // Respect a keyfile that is already loaded *and* matches this document (hint match),
                    // like MWS; otherwise reset and prompt for the correct one up front.
                    if (!CryptoWrapper.HasKeyfile || !CryptoWrapper.MatchKeyfileHint(blob))
                    {
                        CryptoWrapper.ResetKeyfile();
                        if (!await PromptLoadKeyfileAsync(name))
                        {
                            await RestoreCreds(previous);
                            return;
                        }
                    }
                }
                else
                {
                    // Password-only document: any loaded keyfile would be blended into the key and fail
                    // the decrypt (Core's VerifyKeyfileHint rejects it), so it must be cleared.
                    CryptoWrapper.ResetKeyfile();
                }

                bool keyfileLoaded = CryptoWrapper.HasKeyfile;

                string? password = await PasswordDialog.ShowAsync(
                    this, "Open encrypted document",
                    keyfileLoaded
                        ? $"Enter the password for {name}. (Keyfile loaded.)"
                        : $"Enter the password for {name}.",
                    requireConfirm: false);
                if (password is null)
                {
                    await RestoreCreds(previous);
                    return;
                }

                CryptoWrapper.Password = Encoding.UTF8.GetBytes(password);

                MangoDocument opened;
                ShowBusy("Opening document...");
                try
                {
                    // Key derivation (Argon2id) + decrypt are the slow part — run them off the UI
                    // thread so the busy overlay animates instead of the window freezing.
                    opened = await Task.Run(() =>
                    {
                        CryptoWrapper.DoUpdateFinalKey();
                        return MangoDocument.OpenEncrypted(path);
                    });
                }
                catch (MwException ex) when (ex.Code == MwErrorCode.UnsupportedVersion)
                {
                    // A newer-format document; retrying cannot help.
                    HideBusy();
                    SetStatus("Version mismatch", StatusMode.Error, temporary: true);
                    await MessageDialog.ShowShieldAsync(this, "Version Mismatch", ex.Message);
                    await RestoreCreds(previous);
                    return;
                }
                catch (MwException ex) when (ex.Code == MwErrorCode.NeedsKeyfile)
                {
                    // Document requires a keyfile and none is loaded; retrying cannot help.
                    HideBusy();
                    SetStatus("Keyfile required", StatusMode.Error, temporary: true);
                    await MessageDialog.ShowShieldAsync(this, "Keyfile Missing", ex.Message);
                    await RestoreCreds(previous);
                    return;
                }
                catch
                {
                    // Bad password, wrong keyfile, or a damaged file.
                    HideBusy();

                    // Brute-force throttle: after MaxOpenRetries rejections, lock this file out for
                    // OpenCooldown and stop prompting. The on-screen document keeps its own credentials
                    // (RestoreCreds), so nothing on screen is disturbed.
                    if (++failures > MaxOpenRetries)
                    {
                        _openCooldowns[npath] = DateTime.UtcNow + OpenCooldown;
                        SecurityLogger.Log(
                            $"Open locked out after {failures} failed attempts; cooldown {OpenCooldown.TotalMinutes:0} min.",
                            "Security", name);
                        SetStatus($"Too many attempts. Locked for {OpenCooldown.TotalMinutes:0} minutes.",
                            StatusMode.Warning, temporary: true);
                        await MessageDialog.ShowShieldAsync(this, "Too Many Attempts",
                            $"“{name}” has been locked for {OpenCooldown.TotalMinutes:0} minutes after too many failed attempts.");
                        await RestoreCreds(previous);
                        return;
                    }

                    SetStatus("Could not open the document", StatusMode.Error, temporary: true);
                    string choice = await MessageDialog.ShowShieldAsync(
                        this, "Access Denied",
                        needsKeyfile
                            ? "Could not open the document. The password or keyfile may be incorrect, or the file may be damaged."
                            : "Could not open the document. The password may be incorrect, or the file may be damaged.",
                        "Try Again", "Cancel");
                    if (choice != "Try Again")
                    {
                        await RestoreCreds(previous);
                        return;
                    }
                    continue; // retry with fresh credentials
                }

                _doc = opened;
                Editor.Text = _doc.Text; // still under the overlay (covers a large document)
                ResetEditorView();
                // Arm the redaction overwrite guard only if the file opened clean; a file that already
                // contains █ must not nag on every save.
                _redactionOriginalPath = EditorHasRedactions() ? null : path;
                UpdateTitle();
                HideBusy();
                SetStatus($"Opened {_doc.DisplayName}", StatusMode.Success, temporary: true);
                UpdateCipherPane();
                AddRecentDoc(path);
                WipeCreds(previous);
                return;
            }
        }

        private async Task<bool> PromptLoadKeyfileAsync(string docName)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Select the keyfile for {docName}",
                AllowMultiple = false,
                FileTypeFilter = new[] { KeyFiles, AllFiles },
            });
            if (files.Count == 0)
            {
                SecurityLogger.Log("Keyfile load canceled by user.", "Keyfile", _doc.DisplayName);
                SetStatus("Keyfile load canceled", StatusMode.Information, temporary: true);
                return false;
            }

            string? keyfile = files[0].TryGetLocalPath();
            if (keyfile is null)
            {
                SecurityLogger.Log("Keyfile load canceled by user.", "Keyfile", _doc.DisplayName);
                SetStatus("Keyfile load canceled", StatusMode.Information, temporary: true);
                return false;
            }

            try
            {
                CryptoWrapper.LoadKeyfile(keyfile);
                SecurityLogger.Log($"Keyfile successfully loaded from: {keyfile}", "Keyfile", _doc.DisplayName);
                return true;
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Keyfile load failed: {ex.Message}", "Keyfile", _doc.DisplayName);
                SetStatus("Keyfile could not be loaded", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Keyfile Error",
                    "The specified keyfile could not be loaded.\n\nPlease check the file path and format.");
                return false;
            }
        }

        private async Task<bool> SaveAsync()
        {
            // MangoWriter writes only encrypted .mwe. A document that is untitled, or was imported from a
            // plain .txt, has no .mwe target yet, so it goes through Save As rather than overwriting the
            // plain file in place.
            if (_doc.FilePath is null || !MangoDocument.IsEncryptedPath(_doc.FilePath))
                return await SaveAsAsync();

            // Redaction overwrite guard: if this document picked up █ redactions this session and Save would
            // overwrite the still-un-redacted original on disk, steer toward the safe path (a new copy).
            if (_doc.FilePath == _redactionOriginalPath && EditorHasRedactions())
            {
                string choice = await MessageDialog.ShowShieldAsync(
                    this, "Redaction Overwrite Warning",
                    "Saving now will permanently remove the redacted text from the original document.\n\n" +
                    "Choose \"Save As…\" to write a new redacted copy and keep the original file intact, " +
                    "or \"Save & Overwrite\" to replace the original.",
                    "Save As…", "Save & Overwrite", "Cancel");

                if (choice == "Save As…") return await SaveAsAsync();
                if (choice != "Save & Overwrite") return false; // Cancel or dialog closed
            }

            return await WriteToAsync(_doc.FilePath);
        }

        private async Task<bool> SaveAsAsync()
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save As",
                DefaultExtension = "mwe",
                SuggestedFileName = _doc.DisplayName,
                FileTypeChoices = new[] { MangoFiles },
            });
            if (file is null) return false;

            string? path = file.TryGetLocalPath();
            if (path is null) return false;

            // Enforce the encrypted extension even if the user typed a different one.
            if (!MangoDocument.IsEncryptedPath(path))
                path += MangoDocument.EncryptedExtension;

            return await WriteToAsync(path);
        }

        // The single write path: always encrypted. Keys the engine first (prompting to set a password
        // the first time), then seals the current text to the .mwe target.
        private async Task<bool> WriteToAsync(string path)
        {
            if (!await EnsureKeyedAsync()) return false;

            _doc.Text = Editor.Text;
            try
            {
                _doc.SaveEncrypted(path);
                // Re-arm the overwrite guard against this path's new on-disk state: if we just wrote clean
                // content, a later redact + Save would destroy it (so guard it); if we wrote redactions, the
                // disk copy already has them and there is no un-redacted original left to protect.
                _redactionOriginalPath = EditorHasRedactions() ? null : path;
                UpdateTitle();
                SetStatus($"Saved {_doc.DisplayName}", StatusMode.Success, temporary: true);
                AddRecentDoc(path);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("Save failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Save failed", ex.Message);
                return false;
            }
        }

        // Make sure the engine has a key before sealing a .mwe. If none is set yet, prompt the user to
        // choose one (with confirmation). Returns false if the user cancelled.
        private async Task<bool> EnsureKeyedAsync()
        {
            if (CryptoWrapper.HasPassword) return true;

            string? password = await PasswordDialog.ShowAsync(
                this, "Set a password",
                "Choose a password for this encrypted document. You will need it to open the file again.",
                requireConfirm: true);
            if (password is null) return false;

            CryptoWrapper.Password = Encoding.UTF8.GetBytes(password);
            // First keying runs Argon2id (subsequent saves reuse the cached key) — show the busy overlay
            // and derive off the UI thread, matching the lock/unlock/keyfile credential flows.
            await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            return true;
        }

        // Drop all session credentials so the next document starts fresh: no password, no keyfile.
        // (ResetKeyfile leaves a valid all-zero KeyfileHint, which the decrypt path requires; the Core
        // ClearSensitiveData would null the hint instead and break the next open.)
        private static void ClearSessionKey()
        {
            CryptoWrapper.Password = null!; // null clears the password and the derived key
            CryptoWrapper.ResetKeyfile();   // clears keyfile + sets KeyfileHint back to EmptyHint
        }

        // A snapshot of the full credential set, so a cancelled/failed open can put back exactly what
        // the document that stays on screen needs.
        private readonly record struct Creds(byte[]? Password, byte[]? Keyfile, byte[]? Hint, byte[]? Name);

        private static Creds SnapshotCreds() => new(
            CryptoWrapper.Password, CryptoWrapper.Keyfile, CryptoWrapper.KeyfileHint, CryptoWrapper.KeyfileName);

        private async Task RestoreCreds(Creds c)
        {
            CryptoWrapper.Keyfile = c.Keyfile!;                 // null clears
            CryptoWrapper.KeyfileHint = c.Hint ?? new byte[4];  // never leave the hint null
            CryptoWrapper.KeyfileName = c.Name!;
            CryptoWrapper.Password = c.Password!;               // null clears; the setter wipes the arg
            // Re-establishing the kept document's key re-runs Argon2id; show the overlay only when a
            // derive actually happens (a plain cancel with no password restores nothing to derive).
            if (c.Password is { Length: > 0 })
                await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            UpdateCipherPane(); // keep the cipher pane in step with the restored document's keyfile
        }

        private static void WipeCreds(Creds c)
        {
            if (c.Password != null) Array.Clear(c.Password);
            if (c.Keyfile != null) Array.Clear(c.Keyfile);
        }

        // ---------- recent documents ----------

        private void AddRecentDoc(string path)
        {
            if (!UiSettings.TrackRecent) return; // tracking disabled: don't record
            UiSettings.AddRecent(path);
            RebuildRecentMenu();
        }

        private void RebuildRecentMenu()
        {
            RecentMenu.Items.Clear();

            var recent = UiSettings.GetRecent();
            if (recent.Count == 0)
            {
                RecentMenu.Items.Add(new MenuItem { Header = "(no recent files)", IsEnabled = false });
                return;
            }

            foreach (string path in recent)
            {
                string captured = path;
                var item = new MenuItem { Header = Path.GetFileName(path) };
                ToolTip.SetTip(item, path);
                item.Click += (_, _) => _ = OpenRecentAsync(captured);
                RecentMenu.Items.Add(item);
            }

            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear Recent Files" };
            clear.Click += (_, _) => { UiSettings.ClearRecent(); RebuildRecentMenu(); };
            RecentMenu.Items.Add(clear);
        }

        private async Task OpenRecentAsync(string path)
        {
            if (!File.Exists(path))
            {
                SetStatus("File not found", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "File Not Found",
                    $"The file no longer exists:\n\n{path}");
                UiSettings.RemoveRecent(path);
                RebuildRecentMenu();
                return;
            }

            if (!await ConfirmDiscardAsync()) return;
            await OpenEncryptedAsync(path); // the recent list only ever holds .mwe documents
        }

        // Returns true when it is safe to discard the current document (saved, or user chose to
        // discard); false when the user cancelled.
        private async Task<bool> ConfirmDiscardAsync()
        {
            _doc.Text = Editor.Text;
            if (!_doc.IsDirty) return true;

            string choice = await MessageDialog.ShowAsync(
                this, "MangoWriter",
                $"Save changes to {_doc.DisplayName}?",
                "Save", "Don't Save", "Cancel");

            return choice switch
            {
                "Save" => await SaveAsync(),
                "Don't Save" => true,
                _ => false,
            };
        }

        // ---------- Edit (delegated to the editor) ----------

        private void OnUndo(object? sender, RoutedEventArgs e) => Editor.Undo();
        private void OnRedo(object? sender, RoutedEventArgs e) => Editor.Redo();
        // ---------- clipboard: encrypted by default (MWS MangoTextBox model) ----------
        // By default copy/cut do NOT leak plaintext to the system clipboard: the selection is encrypted
        // with the document key and placed under a private format, so only MangoWriter can paste it back.
        // "Allow Plaintext Clipboard" (Security menu, default OFF) opts into real text, with a warning.
        private static readonly DataFormat<byte[]> MangoClipboardFormat =
            DataFormat.CreateBytesApplicationFormat("MangoEncrypted");

        // Written alongside every encrypted copy as an identity marker, so paste can tell OUR clipboard
        // (serve the sidecar) from another app's or another MangoWriter instance's encrypted blob. The
        // token is random per-process and lives only in memory, so a previous run's leftover clipboard is
        // correctly treated as "not ours". Nothing else can forge it, so no foreign app can impersonate us.
        private static readonly DataFormat<byte[]> MangoOwnerFormat =
            DataFormat.CreateBytesApplicationFormat("MangoWriterOwner");
        private static readonly byte[] OwnerToken = RandomNumberGenerator.GetBytes(16);

        // Authoritative plaintext of our last encrypted copy, in page-locked zero-on-dispose memory. Paste
        // reads THIS (instant, no crypto), never our own clipboard blob; being key-independent it survives
        // lock/unlock and password/keyfile changes like the editor text. Wiped on each new encrypted copy,
        // on a plaintext copy (the OS text becomes authoritative), and on exit.
        private readonly SecureClipboardBuffer _sidecar = new();

        private bool _allowPlaintextClipboard;

        private void OnCut(object? sender, RoutedEventArgs e) => _ = ClipboardCopyAsync(cut: true);
        private void OnCopy(object? sender, RoutedEventArgs e) => _ = ClipboardCopyAsync(cut: false);
        private void OnPaste(object? sender, RoutedEventArgs e) => _ = ClipboardPasteAsync();

        private async void OnToggleAllowPlaintextClipboard(object? sender, RoutedEventArgs e)
        {
            bool enabling = AllowPlaintextClipboardItem.IsChecked; // the CheckBox has already toggled

            if (enabling)
            {
                // Lowering the clipboard's protection is a security-reducing action, so warn and
                // re-authenticate first (MWS parity); revert the toggle if the user backs out.
                if (!await ConfirmEnablePlaintextClipboardAsync())
                {
                    AllowPlaintextClipboardItem.IsChecked = false;
                    _allowPlaintextClipboard = false;
                    SetStatus("Plaintext clipboard not enabled", StatusMode.Information, temporary: true);
                    return;
                }
                _allowPlaintextClipboard = true;
                SecurityLogger.Log("User enabled plaintext clipboard mode.", "Clipboard", _doc.DisplayName);
                SetStatus("Plaintext clipboard ENABLED (temporary) — copies leave unencrypted", StatusMode.Warning, temporary: true);
            }
            else
            {
                _allowPlaintextClipboard = false;
                SecurityLogger.Log("User disabled plaintext clipboard mode.", "Clipboard", _doc.DisplayName);
                SetStatus("Clipboard encryption restored", StatusMode.Success, temporary: true);
            }
        }

        // Warn about the exposure, then require the document password before enabling plaintext clipboard.
        private async Task<bool> ConfirmEnablePlaintextClipboardAsync()
        {
            string choice = await MessageDialog.ShowShieldAsync(this, "Clipboard Security Warning",
                "Enabling plaintext clipboard lets copied text leave MangoWriter unencrypted — exposing it to " +
                "clipboard snooping, keyloggers, or other applications.\n\nThis setting is temporary (not saved) " +
                "and requires your password now.\n\nContinue?",
                "Continue", "Cancel");
            if (choice != "Continue")
            {
                SecurityLogger.Log("Plaintext clipboard enable declined at warning.", "Clipboard", _doc.DisplayName);
                return false;
            }

            // Re-authenticate. With no key set yet there is nothing to verify against, so establish one.
            if (!CryptoWrapper.HasPassword)
                return await EnsureKeyedAsync();

            string? entered = await PasswordDialog.ShowAsync(this, "Verify password",
                "Enter the document password to enable plaintext clipboard.", requireConfirm: false);
            if (entered is null)
            {
                SecurityLogger.Log("Plaintext clipboard enable canceled at password prompt.", "Clipboard", _doc.DisplayName);
                return false;
            }
            if (entered.Length == 0 ||
                !Encoding.UTF8.GetBytes(entered).AsSpan().SequenceEqual(CryptoWrapper.Password))
            {
                await MessageDialog.ShowAsync(this, "Authentication Failed", "Incorrect password.", "OK");
                SecurityLogger.Log("Plaintext clipboard enable aborted — incorrect password.", "Clipboard", _doc.DisplayName);
                return false;
            }
            return true;
        }

        // Tunneling key handler on the editor: steals the platform copy/cut/paste gestures so our model
        // runs instead of AvaloniaEdit's plaintext built-ins (otherwise Ctrl+C would bypass encryption).
        private void OnEditorClipboardKey(object? sender, KeyEventArgs e)
        {
            // Match the platform command modifier (Cmd on macOS, Ctrl elsewhere) plus the classic
            // Insert/Delete variants, so NO copy/cut/paste gesture slips through to AvaloniaEdit's
            // plaintext built-ins.
            bool mac = OperatingSystem.IsMacOS();
            var cmd = mac ? KeyModifiers.Meta : KeyModifiers.Control;

            if (e.KeyModifiers == cmd)
            {
                switch (e.Key)
                {
                    case Key.C: e.Handled = true; _ = ClipboardCopyAsync(cut: false); return;
                    case Key.X: e.Handled = true; _ = ClipboardCopyAsync(cut: true); return;
                    case Key.V: e.Handled = true; _ = ClipboardPasteAsync(); return;
                }
            }
            if (!mac)
            {
                if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Insert) { e.Handled = true; _ = ClipboardCopyAsync(cut: false); }
                else if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.Insert) { e.Handled = true; _ = ClipboardPasteAsync(); }
                else if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.Delete) { e.Handled = true; _ = ClipboardCopyAsync(cut: true); }
            }
        }

        // Tunneling key handler on the editor for MangoWriter's own Find/Replace commands, so they run
        // BEFORE AvaloniaEdit's built-in search panel (which also claims Ctrl+F / F3). Platform-aware:
        // Cmd on macOS, where Cmd+H is reserved for Hide, so Replace is Option+Cmd+F and Find Next/Prev
        // use Cmd+G / Cmd+Shift+G instead of F3.
        private void OnEditorCommandKey(object? sender, KeyEventArgs e)
        {
            bool mac = OperatingSystem.IsMacOS();
            var cmd = mac ? KeyModifiers.Meta : KeyModifiers.Control;

            // Find
            if (e.KeyModifiers == cmd && e.Key == Key.F) { e.Handled = true; OnFind(this, new RoutedEventArgs()); return; }

            // Replace
            if (mac)
            {
                if (e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Alt) && e.Key == Key.F) { e.Handled = true; OnReplace(this, new RoutedEventArgs()); return; }
            }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.H) { e.Handled = true; OnReplace(this, new RoutedEventArgs()); return; }

            // Find Next / Previous
            if (mac)
            {
                if (e.KeyModifiers == KeyModifiers.Meta && e.Key == Key.G) { e.Handled = true; OnFindNext(this, new RoutedEventArgs()); return; }
                if (e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift) && e.Key == Key.G) { e.Handled = true; OnFindPrevious(this, new RoutedEventArgs()); return; }
            }
            else
            {
                if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F3) { e.Handled = true; OnFindNext(this, new RoutedEventArgs()); return; }
                if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.F3) { e.Handled = true; OnFindPrevious(this, new RoutedEventArgs()); return; }
            }

            // Redact Selection (Ctrl+Shift+R; Cmd+Shift+R on macOS)
            if (e.KeyModifiers == (cmd | KeyModifiers.Shift) && e.Key == Key.R) { e.Handled = true; OnRedactSelection(this, new RoutedEventArgs()); return; }

            // Bulk Redaction dialog (Ctrl+Alt+R; Cmd+Alt+R on macOS)
            if (e.KeyModifiers == (cmd | KeyModifiers.Alt) && e.Key == Key.R) { e.Handled = true; OnRedaction(this, new RoutedEventArgs()); return; }
        }

        private async Task ClipboardCopyAsync(bool cut)
        {
            string sel = Editor.SelectedText ?? string.Empty;
            if (sel.Length == 0) return;
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip is null) return;

            if (_allowPlaintextClipboard)
            {
                _sidecar.Clear(); // plaintext mode: the OS clipboard text is authoritative; we own nothing to serve
                await clip.SetTextAsync(sel);
                SetStatus(cut ? "Plaintext cut to clipboard (plaintext mode)" : "Plaintext copied to clipboard (plaintext mode)",
                          StatusMode.Warning, temporary: true);
            }
            else
            {
                if (!await EnsureKeyedAsync()) return; // prompts to set a password the first time
                byte[] enc = CryptoWrapper.Encrypt(sel);
                _sidecar.Set(sel); // our authoritative plaintext — paste serves this, never the blob below
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(MangoClipboardFormat, enc));    // encrypted content (never decoded by us anymore)
                data.Add(DataTransferItem.Create(MangoOwnerFormat, OwnerToken)); // identity: "this clipboard is ours"
                await clip.SetDataAsync(data);
                SecurityLogger.Log(cut ? "Cut (encrypted) to clipboard." : "Copied (encrypted) to clipboard.", "Clipboard", _doc.DisplayName);
                SetStatus(cut ? "Encrypted content cut to clipboard" : "Encrypted content copied to clipboard",
                          StatusMode.Information, temporary: true);
            }

            if (cut && Editor.SelectionLength > 0)
                Editor.Document.Remove(Editor.SelectionStart, Editor.SelectionLength);
        }

        private async Task ClipboardPasteAsync()
        {
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip is null) return;

            // Is this our own clipboard? The owner token is written only by THIS running instance, so its
            // presence means the encrypted selection we copied is still current — serve it straight from the
            // sidecar (instant plaintext; we never decode our own blob, and it survives lock/unlock/rekey).
            if (await ClipboardIsOursAsync() && _sidecar.HasValue)
            {
                ReplaceSelection(NormalizeNewlines(_sidecar.GetString()!));
                SetStatus("Pasted encrypted clipboard content", StatusMode.Success, temporary: true);
                return;
            }

            // Otherwise it's foreign — another app took the clipboard, or it holds another MangoWriter
            // instance's encrypted blob we can't read — so paste whatever plain text is there, or report none.
            string? text = await clip.TryGetTextAsync();
            if (!string.IsNullOrEmpty(text))
            {
                ReplaceSelection(NormalizeNewlines(text));
                SetStatus("Pasted plain text from clipboard", StatusMode.Success, temporary: true);
            }
            else
            {
                SetStatus("Clipboard has nothing to paste", StatusMode.Warning, temporary: true);
            }
        }

        // On exit, clear the OS clipboard if it still holds our private encrypted format, so an
        // encrypted selection copied this session does not linger after MangoWriter closes.
        // (MWS parity: ExitMenuHandler.OnFormClosed → Clipboard.Clear() when MangoEncrypted is present.
        // We clear on presence of our private format rather than decrypt-to-verify — simpler, and the
        // security goal is the same: never leave our ciphertext on the clipboard after we're gone.)
        private async Task WipeEncryptedClipboardOnExitAsync()
        {
            try
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clip is null) return;

                byte[]? enc = await clip.TryGetValueAsync(MangoClipboardFormat);
                if (enc is null || enc.Length == 0) return; // not our data — leave it alone

                await clip.ClearAsync();
                SecurityLogger.Log("Encrypted clipboard wiped on exit.", "Clipboard", _doc.DisplayName);
            }
            catch
            {
                // Best-effort teardown: never block or crash the exit on a clipboard failure.
            }
        }

        // True if the OS clipboard still carries THIS instance's owner token (written with every encrypted
        // copy). It identifies our own clipboard without decoding the blob; any app's copy replaces every
        // clipboard format at once, so the token's absence means the clipboard has moved on to something else.
        private async Task<bool> ClipboardIsOursAsync()
        {
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip is null) return false;
            try
            {
                byte[]? token = await clip.TryGetValueAsync(MangoOwnerFormat);
                return token is not null && CryptographicOperations.FixedTimeEquals(token, OwnerToken);
            }
            catch { return false; }
        }

        // Replace the selection (or insert at the caret when nothing is selected); undoable.
        private void ReplaceSelection(string text)
        {
            int len = Editor.SelectionLength;
            int start = len > 0 ? Editor.SelectionStart : Editor.CaretOffset;
            Editor.Document.Replace(start, len, text);
            Editor.CaretOffset = start + text.Length;
        }

        private static string NormalizeNewlines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');
        private void OnSelectAll(object? sender, RoutedEventArgs e) => Editor.SelectAll();

        // Edit -> Delete. Removes the selection, or the single character at the caret when there is no
        // selection (matching the WinForms build). One edit = one undo step.
        private void OnDelete(object? sender, RoutedEventArgs e)
        {
            int len = Editor.SelectionLength;
            if (len > 0)
                Editor.Document.Remove(Editor.SelectionStart, len);
            else if (Editor.CaretOffset < Editor.Document.TextLength)
                Editor.Document.Remove(Editor.CaretOffset, 1);
        }

        // Edit -> Go To. Moves the caret to the start of a 1-based line and scrolls it into view.
        private async void OnGoTo(object? sender, RoutedEventArgs e)
        {
            int? picked = await GoToDialog.ShowAsync(this, Editor.TextArea.Caret.Line, Editor.Document.LineCount);
            if (picked is not { } line) return;
            line = Math.Clamp(line, 1, Editor.Document.LineCount);
            Editor.CaretOffset = Editor.Document.GetLineByNumber(line).Offset;
            Editor.ScrollToLine(line);
            Editor.TextArea.Caret.BringCaretToView();
            Editor.Focus();
        }

        // Enable/disable the right-click items to mirror the current selection/clipboard state.
        private void RefreshContextMenu()
        {
            bool hasSelection = Editor.SelectionLength > 0;
            bool hasText = Editor.Document.TextLength > 0;
            CtxUndo.IsEnabled = Editor.CanUndo;
            CtxCut.IsEnabled = hasSelection;
            CtxCopy.IsEnabled = hasSelection;
            CtxDelete.IsEnabled = hasSelection;
            CtxRedact.IsEnabled = hasSelection;
            CtxSelectAll.IsEnabled = hasText;
            // Paste stays enabled: the paste flow no-ops on an empty or incompatible clipboard.
        }

        // ---------- Find / Replace (4a) ----------

        public enum FindSeverity { Info, Success, Warning, Error }

        private FindDialog? _findDialog;
        private FindReplaceDialog? _findReplaceDialog;
        private RedactDialog? _redactDialog;

        // Called by the Find / Find & Replace dialogs to surface status in the main status bar.
        internal void FindStatus(string message, FindSeverity severity)
        {
            StatusMode mode = severity switch
            {
                FindSeverity.Success => StatusMode.Success,
                FindSeverity.Warning => StatusMode.Warning,
                FindSeverity.Error => StatusMode.Error,
                _ => StatusMode.Information,
            };
            SetStatus(message, mode, temporary: true);
        }

        // ---------- Redaction ----------

        private bool EditorHasRedactions() => Editor.Text.Contains(RedactionMask.Block);

        // Replace the current selection with █ blocks (grapheme-safe), as a single undo step. With no
        // selection, redact the next grapheme at the caret, matching the old WinForms build. Redaction is
        // local and in-place — not a content-egress path — so it needs no key/credential gate; the only
        // safety is the save-overwrite warning (see SaveAsync).
        private void OnRedactSelection(object? sender, RoutedEventArgs e)
        {
            int start = Editor.SelectionStart;
            int length = Editor.SelectionLength;

            if (length == 0)
            {
                length = RedactionMask.NextTextElementLength(Editor.Text, start);
                if (length <= 0) return; // nothing to redact (empty document or caret at end)
            }

            string masked = RedactionMask.Mask(Editor.Document.GetText(start, length));
            Editor.Document.Replace(start, length, masked); // single undo step
            Editor.Select(start, masked.Length);            // keep the redaction selected
            SetStatus("Redacted selection", StatusMode.Information, temporary: true);
        }

        // Bulk redaction: the modeless preset/literal dialog (Redact / Redact All). Modeless like Find.
        private void OnRedaction(object? sender, RoutedEventArgs e)
        {
            if (_redactDialog == null)
            {
                _redactDialog = new RedactDialog();
                _redactDialog.Attach(Editor, this);
                _redactDialog.Closed += (_, _) => _redactDialog = null;
                _redactDialog.Show(this);
            }
            else if (!_redactDialog.IsVisible)
            {
                _redactDialog.Show(this);
            }
            _redactDialog.Activate();
            _redactDialog.FocusInput();
        }

        private void OnFind(object? sender, RoutedEventArgs e)
        {
            if (_findDialog == null)
            {
                _findDialog = new FindDialog();
                _findDialog.Attach(Editor, this);
                _findDialog.Closed += (_, _) => _findDialog = null;
                _findDialog.Show(this);
            }
            else if (!_findDialog.IsVisible)
            {
                _findDialog.Show(this);
            }
            _findDialog.Activate();
            _findDialog.FocusInput();
        }

        private void OnReplace(object? sender, RoutedEventArgs e)
        {
            if (_findReplaceDialog == null)
            {
                _findReplaceDialog = new FindReplaceDialog();
                _findReplaceDialog.Attach(Editor, this);
                _findReplaceDialog.Closed += (_, _) => _findReplaceDialog = null;
                _findReplaceDialog.Show(this);
            }
            else if (!_findReplaceDialog.IsVisible)
            {
                _findReplaceDialog.Show(this);
            }
            _findReplaceDialog.Activate();
            _findReplaceDialog.FocusInput();
        }

        // F3 / Shift+F3 drive whichever search dialog is open (Replace takes precedence when both are).
        private void OnFindNext(object? sender, RoutedEventArgs e)
        {
            if (_findReplaceDialog is { IsVisible: true } r && r.HasQuery) r.FindNext();
            else if (_findDialog is { IsVisible: true } d && d.HasQuery) d.FindNext();
            else OnFind(sender, e);
        }

        private void OnFindPrevious(object? sender, RoutedEventArgs e)
        {
            if (_findReplaceDialog is { IsVisible: true } r && r.HasQuery) r.FindPrevious();
            else if (_findDialog is { IsVisible: true } d && d.HasQuery) d.FindPrevious();
            else OnFind(sender, e);
        }

        // ---------- Format ----------

        private void OnToggleWordWrap(object? sender, RoutedEventArgs e)
        {
            Editor.WordWrap = !Editor.WordWrap;
            WordWrapItem.IsChecked = Editor.WordWrap;
            UiSettings.WordWrap = Editor.WordWrap;
        }

        // ---------- View (zoom) ----------

        private void OnZoomIn(object? sender, RoutedEventArgs e) => ApplyZoom(Editor.FontSize + 1);
        private void OnZoomOut(object? sender, RoutedEventArgs e) => ApplyZoom(Editor.FontSize - 1);
        private void OnZoomReset(object? sender, RoutedEventArgs e) => ApplyZoom(BaseFontSize);

        private void ApplyZoom(double size)
        {
            size = Math.Clamp(size, 8, 48);
            Editor.FontSize = size;
            ZoomText.Text = $"{Math.Round(size / BaseFontSize * 100)}%";
            UiSettings.FontSize = size;
        }

        // View -> Line Numbers.
        private void OnToggleLineNumbers(object? sender, RoutedEventArgs e)
        {
            Editor.ShowLineNumbers = !Editor.ShowLineNumbers;
            LineNumbersItem.IsChecked = Editor.ShowLineNumbers;
            UiSettings.ShowLineNumbers = Editor.ShowLineNumbers;
        }

        // Format -> Font. Cross-platform family + size picker; persists the choice.
        private async void OnFont(object? sender, RoutedEventArgs e)
        {
            var choice = await FontDialog.ShowAsync(this, Editor.FontFamily, Editor.FontSize);
            if (choice is not { } font) return;
            Editor.FontFamily = font.Family;
            ApplyZoom(font.Size);                    // keeps the zoom readout and persisted size in step
            UiSettings.FontFamily = font.Family.Name;
        }

        private void ApplySavedFontFamily()
        {
            string saved = UiSettings.FontFamily;
            if (!string.IsNullOrWhiteSpace(saved))
                Editor.FontFamily = new Avalonia.Media.FontFamily(saved);
        }

        // ---------- Session lock ----------

        private static readonly Bitmap? IconLock = LoadStatusIcon("lock.png");
        private static readonly Bitmap? IconUnlock = LoadStatusIcon("unlock.png");

        private bool _isLocked;
        private SessionVerifier? _verifier;

        // Security -> Lock Session (only reachable while unlocked; the menu is disabled when locked).
        private void OnLockSession(object? sender, RoutedEventArgs e) => _ = LockSessionAsync();

        // Status-bar lock icon: toggles. It stays clickable while locked (only the editor + menu are
        // disabled), so it is the affordance used to unlock.
        private void OnLockToggle(object? sender, RoutedEventArgs e) =>
            _ = _isLocked ? UnlockSessionAsync() : LockSessionAsync();

        private async Task LockSessionAsync()
        {
            if (_isLocked) return;

            // A session key is required to seal the verifier probe. A document opened from disk always
            // has one; a brand-new unsaved document may not, so establish one first (MWS parity).
            if (!CryptoWrapper.HasPassword)
            {
                string? pwd = await PasswordDialog.ShowAsync(this, "Lock Session",
                    "Set a password to lock this session.", requireConfirm: true);
                if (pwd is null) return; // canceled -> abort lock
                CryptoWrapper.Password = Encoding.UTF8.GetBytes(pwd);
                await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            }

            // Lock no longer touches the OS clipboard: the content we copied lives in the sidecar (in-process,
            // key-independent, scrubbed memory), so it simply survives the lock like the editor text — nothing
            // to back up or restore, and the user's clipboard is left untouched.
            _verifier = SessionVerifier.Create(); // seal a random probe with the current key
            CryptoWrapper.Password = null!;        // wipe the key from memory while locked
            _isLocked = true;
            ApplyLockState();
            AutoLockService.NotifyLocked(); // stop the idle timer while locked
            SecurityLogger.Log("Session locked.", "Security", _doc.DisplayName);
            SetStatus("Session locked", StatusMode.Information, temporary: true);
        }

        private async Task UnlockSessionAsync()
        {
            if (!_isLocked) return;

            string? pwd = await PasswordDialog.ShowAsync(this, "Unlock Session",
                "Enter your password to unlock this session.", requireConfirm: false);
            if (pwd is null) return; // canceled -> stay locked

            CryptoWrapper.Password = Encoding.UTF8.GetBytes(pwd);
            await RunBusyAsync("Unlocking...", CryptoWrapper.DoUpdateFinalKey);

            if (_verifier == null || !_verifier.Verify())
            {
                CryptoWrapper.Password = null!; // wrong password -> re-wipe, remain locked
                SecurityLogger.Log("Unlock failed - incorrect password.", "Security", _doc.DisplayName);
                SetStatus("Incorrect password", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Access Denied", "The password is incorrect.");
                return;
            }

            // Password verified -> unlock NOW. Access is settled by the password alone; the clipboard is
            // handled next and must never gate entry (the old "Cancel aborts unlock" coupling locked an
            // authenticated user out of their own document over a clipboard preference).
            _verifier.Dispose();
            _verifier = null;
            _isLocked = false;
            ApplyLockState();
            AutoLockService.NotifyUnlocked(); // resume the idle timer (if enabled)
            SecurityLogger.Log("Session unlocked.", "Security", _doc.DisplayName);
            SetStatus("Session unlocked", StatusMode.Information, temporary: true);

            // No clipboard restore step: the sidecar is resident and key-independent, so a paste after unlock
            // serves it instantly. The old backup/clear-on-lock, restore-on-unlock, and the conflict-resolution
            // dialog are all gone — unlock never touches the user's clipboard.
        }

        // Reflects the lock state in the UI: the opaque editor cover, the lock-icon glyph + tooltip,
        // and disabling the editor + menu (the status bar stays live so the lock icon can unlock).
        private void ApplyLockState()
        {
            LockOverlay.IsVisible = _isLocked;
            Editor.IsEnabled = !_isLocked;
            MainMenu.IsEnabled = !_isLocked;
            LockIconImage.Source = _isLocked ? IconLock : IconUnlock;
            ToolTip.SetTip(LockButton, _isLocked ? "Unlock session" : "Lock session");
        }

        // Any top-level keyboard/pointer activity defers auto-lock.
        private void OnUserActivity(object? sender, RoutedEventArgs e) => AutoLockService.ResetIdle();

        // Security -> Auto-Lock (checkable). ToggleType=CheckBox flips IsChecked before this fires,
        // so IsChecked is the requested new state.
        private async void OnAutoLock(object? sender, RoutedEventArgs e)
        {
            if (AutoLockItem.IsChecked)
            {
                int? minutes = await AutoLockDialog.ShowAsync(this, AutoLockService.ReadMinutes());
                if (minutes is null)
                {
                    AutoLockItem.IsChecked = false; // user canceled -> revert the check
                    return;
                }
                AutoLockService.Save(true, minutes.Value);
                SecurityLogger.Log($"Auto-lock enabled ({minutes.Value} min).", "Security", _doc.DisplayName);
                SetStatus($"Auto-lock enabled ({minutes.Value} min)", StatusMode.Success, temporary: true);
            }
            else
            {
                AutoLockService.Save(false, AutoLockService.ReadMinutes());
                SecurityLogger.Log("Auto-lock disabled.", "Security", _doc.DisplayName);
                SetStatus("Auto-lock disabled", StatusMode.Success, temporary: true);
            }
        }

        // Fired by the idle timer. Only locks when there is something to protect (a session key);
        // never prompts, so an unattended machine locks silently.
        private async Task AutoLockFireAsync()
        {
            if (_isLocked || !CryptoWrapper.HasPassword) return;
            await LockSessionAsync(); // HasPassword is true here, so this never prompts
            if (_isLocked)
            {
                SecurityLogger.Log("Auto-lock fired (inactivity).", "Security", _doc.DisplayName);
                SetStatus("Auto-locked due to inactivity", StatusMode.Warning, temporary: true);
            }
        }

        // ---------- Admin ----------

        // Admin -> Track Recent Files. A plain per-user toggle (default ON). Turning it OFF also wipes
        // the stored recent-file history. (No cross-platform admin gate yet — parked follow-up.)
        private void OnToggleTrackRecentFiles(object? sender, RoutedEventArgs e)
        {
            bool tracking = TrackRecentFilesItem.IsChecked; // the CheckBox has already toggled
            UiSettings.TrackRecent = tracking;
            if (!tracking)
            {
                UiSettings.ClearRecent();
                RebuildRecentMenu();
            }
            SetStatus("Recent file tracking " + (tracking ? "enabled" : "disabled"),
                StatusMode.Information, temporary: true);
        }

        private async void OnAutoBackupSettings(object? sender, RoutedEventArgs e) =>
            await AutoBackupDialog.ShowAsync(this);

        // IEditorContext — the narrow view AutoBackup needs of the editor.
        bool IEditorContext.IsLocked() => _isLocked;
        bool IEditorContext.HasCredentials() => CryptoWrapper.HasPassword;

        bool IEditorContext.IsDirty()
        {
            _doc.Text = Editor.Text; // sync the live text so IsDirty reflects the editor
            return _doc.IsDirty;
        }

        string? IEditorContext.GetText() => Editor.Text;
        string? IEditorContext.GetFilePath() => _doc.FilePath;

        void IEditorContext.SetTransientStatus(string message) =>
            SetStatus(message, StatusMode.Information, temporary: true);

        void IEditorContext.PostToUI(Action action) => Dispatcher.UIThread.Post(action);

        // ---------- Help ----------

        // ---------- Help ----------

        private async void OnAbout(object? sender, RoutedEventArgs e)
        {
            var dialog = new AboutDialog();
            await dialog.ShowDialog(this);
        }

        private async void OnTutorial(object? sender, RoutedEventArgs e) =>
            await LoadHelpDocAsync("Tutorial", "Tutorial.txt");

        private async void OnWhatsNew(object? sender, RoutedEventArgs e) =>
            await LoadHelpDocAsync("What's New", "WhatsNew.txt");

        // Load a bundled help document (Tutorial / What's New) into the editor, as MWS does. Honors the
        // unsaved-changes guard first, then shows it clean under its own label (no bound file).
        private async Task LoadHelpDocAsync(string label, string assetName)
        {
            if (!await ConfirmDiscardAsync()) return;

            string text;
            try
            {
                using var stream = Avalonia.Platform.AssetLoader.Open(
                    new Uri($"avares://MangoWriter/Assets/Help/{assetName}"));
                using var reader = new StreamReader(stream);
                text = reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                SetStatus($"Could not load {label}", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, $"{label} Error",
                    $"Could not load {label}:\n\n{ex.Message}");
                return;
            }

            _doc = MangoDocument.FromText(label, NormalizeNewlines(text));
            ClearSessionKey();          // help text is not encrypted — no password until a Save As
            UpdateCipherPane();
            await SetEditorTextAsync(_doc.Text);
            UpdateTitle();
            SetStatus($"Loaded {label}", StatusMode.Information, temporary: true);
        }

        private async void OnCommandline(object? sender, RoutedEventArgs e)
        {
            string exe = OperatingSystem.IsWindows() ? "MangoWriter.exe" : "MangoWriter";
            string message =
                "Usage:\n" +
                $"{exe} <path-to-document> [-k <path-to-keyfile>]\n\n" +
                "Examples:\n" +
                $"{exe} \"Passwords.mwe\"\n" +
                $"{exe} \"Passwords.mwe\" -k \"Passwords.mwk\"\n\n" +
                "Notes:\n" +
                "- Enclose paths with spaces in quotes.\n" +
                "- The -k argument is optional.";
            await MessageDialog.ShowShieldAsync(this, "Command-line Options", message);
        }

        private async void OnUpdate(object? sender, RoutedEventArgs e)
        {
            string message =
                "To get the latest version, visit:\nhttps://mangowriter.net\n\n" +
                "How to update:\n" +
                "1) Download the latest build for your platform.\n" +
                "2) Close MangoWriter.\n" +
                "3) Replace your existing copy with the new one.\n\n" +
                "Why manual?\n" +
                "MangoWriter is air-gapped by design: no outbound connections, no telemetry, " +
                "no silent updates.";
            await MessageDialog.ShowShieldAsync(this, "Version Update", message);
        }

        private async void OnSupport(object? sender, RoutedEventArgs e)
        {
            var dialog = new SupportDialog();
            await dialog.ShowDialog(this);
        }

        // ---------- Security (password + keyfile) ----------

        private async void OnChangePassword(object? sender, RoutedEventArgs e)
        {
            // Require the current password first when the document already has one (MWS parity):
            // prevents someone at an already-open document from re-keying it without it.
            if (CryptoWrapper.HasPassword)
            {
                string? current = await PasswordDialog.ShowAsync(
                    this, "Change password", "Enter your current password.", requireConfirm: false);
                if (current is null) return; // cancelled

                byte[] entered = Encoding.UTF8.GetBytes(current);
                byte[]? stored = CryptoWrapper.Password; // getter returns a clone
                bool ok = stored != null && CryptographicOperations.FixedTimeEquals(entered, stored);
                CryptographicOperations.ZeroMemory(entered);
                if (stored != null) CryptographicOperations.ZeroMemory(stored);

                if (!ok)
                {
                    SecurityLogger.Log("Change password aborted — incorrect current password.", "Security", _doc.DisplayName);
                    SetStatus("Incorrect password", StatusMode.Error, temporary: true);
                    await MessageDialog.ShowShieldAsync(this, "Authentication Failed",
                        "Incorrect password. Your password was not changed.");
                    return;
                }
            }

            // No clipboard-invalidation warning needed: paste serves the key-independent sidecar, so re-keying
            // never breaks a paste. (The stale blob left on the OS clipboard is simply never decoded.)

            string? password = await PasswordDialog.ShowAsync(
                this, "Change password",
                "Enter a new password for this document. You will need it to open the file again.",
                requireConfirm: true);
            if (password is null) return;

            CryptoWrapper.Password = Encoding.UTF8.GetBytes(password);
            await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            SecurityLogger.Log("User changed session password.", "Security", _doc.DisplayName);
            ApplyCredsChange("Password changed", StatusMode.Information);
        }

        private async void OnGenerateKeyfile(object? sender, RoutedEventArgs e)
        {
            // Nudge toward safe keyfile storage before the picker opens (MWS parity). Non-temporary so it
            // stays visible while the dialog is up; the success/failure status replaces it afterward.
            SetStatus("Choose a secure location for your keyfile (ideally a removable USB drive)", StatusMode.Information);

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Generate keyfile",
                DefaultExtension = "mwk",
                SuggestedFileName = "mangowriter.mwk",
                FileTypeChoices = new[] { KeyFiles },
            });
            if (file is null) return;

            string? path = file.TryGetLocalPath();
            if (path is null) return;

            try
            {
                CryptoWrapper.GenKeyfile(path);
                CryptoWrapper.LoadKeyfile(path);
                SecurityLogger.Log($"Keyfile generated and applied: {path}", "Keyfile", _doc.DisplayName);
            }
            catch (Exception ex)
            {
                SecurityLogger.Log($"Keyfile generation failed: {ex.Message}", "Keyfile", _doc.DisplayName);
                SetStatus("Keyfile generation failed", StatusMode.Error, temporary: true);
                await MessageDialog.ShowShieldAsync(this, "Keyfile Error",
                    $"The keyfile could not be created:\n\n{ex.Message}");
                return;
            }

            if (CryptoWrapper.HasPassword)
                await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            await MessageDialog.ShowAsync(this, "Keyfile",
                "A new keyfile was created and applied. Keep it somewhere safe and separate from the " +
                "document — without both it and the password, the document cannot be opened.", "OK");
            ApplyCredsChange("Keyfile generated", StatusMode.Success);
        }

        private async void OnLoadKeyfile(object? sender, RoutedEventArgs e)
        {
            SecurityLogger.Log("Keyfile load initiated (UI).", "Keyfile", _doc.DisplayName);
            if (!await PromptLoadKeyfileAsync(_doc.DisplayName)) return;
            if (CryptoWrapper.HasPassword)
                await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            ApplyCredsChange("Keyfile loaded", StatusMode.Success);
        }

        private async void OnUnloadKeyfile(object? sender, RoutedEventArgs e)
        {
            SecurityLogger.Log("Keyfile unloaded by user.", "Keyfile", _doc.DisplayName);
            CryptoWrapper.ResetKeyfile();
            // Removing the keyfile changes the blended key, so re-derive (Argon2id) behind the overlay.
            if (CryptoWrapper.HasPassword)
                await RunBusyAsync("Securing your credentials...", CryptoWrapper.DoUpdateFinalKey);
            ApplyCredsChange("Keyfile unloaded", StatusMode.Information);
        }

        // A credential change (password or keyfile) marks the document dirty so the next Save
        // re-encrypts it with the new credentials, matching MW1 — we never write to disk behind the
        // user's back. An empty document has nothing to re-seal, so just note the change.
        private void ApplyCredsChange(string what, StatusMode mode = StatusMode.Information)
        {
            UpdateCipherPane();
            if (Editor.Text.Length > 0)
            {
                _doc.MarkCredentialsChanged();
                SetStatus($"{what} - save to apply", mode, temporary: true);
            }
            else
            {
                SetStatus($"{what} - applies when you save", mode, temporary: true);
            }
            UpdateTitle(); // refresh both the dirty mark and the keyfile suffix
        }

        private void UpdateSecurityMenu() => UnloadKeyfileItem.IsEnabled = CryptoWrapper.HasKeyfile;

        // ---------- keyboard shortcuts (editing shortcuts are handled by the editor) ----------

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // Platform command modifier: Cmd on macOS, Ctrl elsewhere. (Find/Replace are handled in the
            // editor tunnel so they beat AvaloniaEdit's search; these are the uncontested commands.)
            bool mac = OperatingSystem.IsMacOS();
            var cmd = mac ? KeyModifiers.Meta : KeyModifiers.Control;

            if (e.KeyModifiers == cmd)
            {
                switch (e.Key)
                {
                    case Key.N: e.Handled = true; _ = NewFlowAsync(); return;
                    case Key.O: e.Handled = true; _ = OpenFlowAsync(); return;
                    case Key.S: e.Handled = true; _ = SaveAsync(); return;
                    case Key.P: e.Handled = true; OnPrint(this, new RoutedEventArgs()); return;
                    case Key.G: e.Handled = true; OnGoTo(this, new RoutedEventArgs()); return;
                    // Zoom: accept both the top-row '=/+' key (no Shift needed) and the numpad '+'.
                    case Key.Add: case Key.OemPlus: e.Handled = true; OnZoomIn(this, new RoutedEventArgs()); return;
                    case Key.Subtract: case Key.OemMinus: e.Handled = true; OnZoomOut(this, new RoutedEventArgs()); return;
                    case Key.D0: case Key.NumPad0: e.Handled = true; OnZoomReset(this, new RoutedEventArgs()); return;
                }
            }
            else if (e.KeyModifiers == (cmd | KeyModifiers.Shift))
            {
                switch (e.Key)
                {
                    case Key.S: e.Handled = true; _ = SaveAsAsync(); return;
                    // Ctrl+Shift+'=' is how Ctrl+'+' usually arrives on a US layout.
                    case Key.OemPlus: case Key.Add: e.Handled = true; OnZoomIn(this, new RoutedEventArgs()); return;
                }
            }

            base.OnKeyDown(e);
        }

        // ---------- window state persistence ----------

        private void RestoreWindowBounds()
        {
            var b = UiSettings.LoadWindowBounds();
            if (b.Width is > 0 && b.Height is > 0)
            {
                Width = b.Width.Value;
                Height = b.Height.Value;
            }
            if (b.X is { } x && b.Y is { } y)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint(x, y);
            }
            if (b.Maximized)
                WindowState = WindowState.Maximized;
        }

        // If a restored position lands entirely off every connected screen (monitor unplugged, say),
        // pull the window back onto the primary screen so it can't open where it cannot be reached.
        private void EnsureOnScreen()
        {
            if (WindowStartupLocation != WindowStartupLocation.Manual) return;
            var all = Screens?.All;
            if (all is null || all.Count == 0) return;

            foreach (var screen in all)
                if (screen.Bounds.Contains(Position)) return;

            WindowState = WindowState.Normal;
            var primary = Screens!.Primary ?? all[0];
            Position = new PixelPoint(primary.WorkingArea.X + 60, primary.WorkingArea.Y + 60);
        }

        // Persist bounds and view preferences. Size/position are only recorded in the Normal state so a
        // maximized close keeps the last normal size to restore to.
        private void SaveWindowState()
        {
            bool maximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
                UiSettings.SaveWindowBounds(Width, Height, Position.X, Position.Y, maximized);
            else
                UiSettings.SaveWindowBounds(null, null, null, null, maximized);

            UiSettings.WordWrap = Editor.WordWrap;
            UiSettings.FontSize = Editor.FontSize;
        }

        // ---------- close with unsaved-changes guard ----------

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            SaveWindowState();

            if (!_forceClose)
            {
                // Defer the real close so async teardown can run first: the unsaved-changes prompt
                // (when dirty) and the encrypted-clipboard wipe. PromptThenCloseAsync re-invokes
                // Close() with _forceClose set, which lands back here and closes for real.
                e.Cancel = true;
                _ = PromptThenCloseAsync();
            }

            base.OnClosing(e);
        }

        private async Task PromptThenCloseAsync()
        {
            // A locked session can neither save nor review its unsaved changes (the key is wiped and the
            // editor is covered), so refuse to exit until it is unlocked (MWS parity).
            if (_isLocked && _doc.IsDirty)
            {
                SetStatus("Exit canceled — document locked with unsaved changes.", StatusMode.Warning, temporary: true);
                return;
            }

            if (_doc.IsDirty && !await ConfirmDiscardAsync())
                return; // user chose to keep editing — abort the close

            // Wipe any encrypted selection we left on the OS clipboard, and scrub the in-memory sidecar,
            // before exiting (4c-2).
            await WipeEncryptedClipboardOnExitAsync();
            _sidecar.Dispose();

            _forceClose = true;
            Close();
        }
    }
}
