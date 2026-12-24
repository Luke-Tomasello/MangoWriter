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

// PrintService.cs
// The 4d-4 print dispatcher. "Render locally, hand the job to the OS print system." On Windows we
// choose a printer in our own PrinterPickerDialog and draw rasterized Skia pages via PrintDocument.
// On Linux/macOS we render the document to PDF (the zero-plaintext-on-disk win) and pipe the bytes to
// `lp` over stdin, so nothing is ever written to a temp file. The caller has already run the print
// password gate.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MangoWriter.Printing; // Core PageLayout

namespace MangoWriter.Rendering
{
    internal static class PrintService
    {
        // Dispatch a print job. Returns a short description of where it went, or null if the user
        // canceled. Throws on a hard failure (no printers, spooler error, `lp` missing).
        public static async Task<string?> PrintAsync(Window owner, string content, PageLayout layout, string documentName)
        {
            if (OperatingSystem.IsWindows())
                return await PrintWindowsAsync(owner, content, layout, documentName);

            return PrintViaLp(content, layout, documentName);
        }

        [SupportedOSPlatform("windows")]
        private static async Task<string?> PrintWindowsAsync(Window owner, string content, PageLayout layout, string documentName)
        {
            var printers = WindowsPrinting.InstalledPrinters();
            if (printers.Count == 0)
                throw new InvalidOperationException("No printers are installed on this system.");

            var choice = await PrinterPickerDialog.ShowAsync(owner, printers, WindowsPrinting.DefaultPrinter());
            if (choice is null) return null; // canceled the picker

            // A "print to file" printer (Microsoft Print to PDF, XPS Document Writer, ...) would otherwise
            // raise its own save dialog from the spooler AFTER Print() returns, giving us no cancel signal.
            // Drive the save ourselves so a cancel is honest and the output path is ours to report.
            string? outputFile = null;
            var filePrinter = WindowsPrinting.DescribeIfFilePrinter(choice.PrinterName);
            if (filePrinter is { } fp)
            {
                var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = $"Save {fp.Kind} as",
                    DefaultExtension = fp.Extension,
                    SuggestedFileName = SuggestFileName(documentName),
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType(fp.Kind) { Patterns = new[] { "*." + fp.Extension } },
                        new FilePickerFileType("All files") { Patterns = new[] { "*" } },
                    },
                });
                if (file is null) return null; // canceled our save dialog — nothing leaves
                outputFile = file.Path.LocalPath;
            }

            var render = SkiaPdfRenderer.Layout(content, layout, documentName);
            WindowsPrinting.Print(render, choice.PrinterName, choice.Copies, outputFile);
            return outputFile ?? choice.PrinterName;
        }

        private static string SuggestFileName(string documentName)
        {
            string baseName = documentName;
            if (string.IsNullOrWhiteSpace(baseName) || baseName == "Untitled")
                baseName = $"MangoWriter_{DateTime.Now:yyyyMMdd_HHmmss}";
            return baseName;
        }

        // Pipe a rendered PDF to `lp` over stdin (CUPS). No temp file, so no plaintext PDF lands on disk.
        private static string? PrintViaLp(string content, PageLayout layout, string documentName)
        {
            byte[] pdf = SkiaPdfRenderer.RenderPdf(content, layout, documentName);

            var psi = new ProcessStartInfo("lp")
            {
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            Process proc;
            try
            {
                proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start 'lp'.");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Could not run 'lp'. A CUPS print system (the 'lp' command) is required to print on this platform.", ex);
            }

            using (proc)
            {
                proc.StandardInput.BaseStream.Write(pdf, 0, pdf.Length);
                proc.StandardInput.Close();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    string err = proc.StandardError.ReadToEnd();
                    throw new InvalidOperationException(
                        $"The print system rejected the job (lp exit {proc.ExitCode}).{(err.Length > 0 ? "\n\n" + err : string.Empty)}");
                }
            }

            return "the default printer";
        }
    }
}
