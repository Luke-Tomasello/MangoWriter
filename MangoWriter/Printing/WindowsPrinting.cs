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

// WindowsPrinting.cs
// Windows-only print path. System.Drawing.Common gives us the printer plumbing (PrintDocument /
// PrinterSettings) but NOT a dialog, so the printer is chosen in our own Avalonia PrinterPickerDialog
// and passed in here. We don't re-lay-out text with GDI; instead we rasterize each page with the same
// SkiaPdfRenderer used for the preview and PDF (at 300 DPI) and blit it onto the page, so screen, PDF
// and paper are byte-for-byte the same layout. Every member is guarded by OperatingSystem.IsWindows()
// at the call site (PrintService), and marked [SupportedOSPlatform] so the analyzer is satisfied.

using System;
using System.Collections.Generic;
using System.Drawing;               // System.Drawing.Image (GDI+)
using System.Drawing.Printing;      // PrintDocument / PrinterSettings
using System.IO;
using System.Runtime.InteropServices; // winspool P/Invoke (port lookup)
using System.Runtime.Versioning;
using MangoWriter.Printing;         // Core PageLayout
using MangoWriter.Rendering;        // SkiaPdfRenderer

namespace MangoWriter.Rendering
{
    [SupportedOSPlatform("windows")]
    internal static class WindowsPrinting
    {
        private const float PrintDpi = 300f;

        public static IReadOnlyList<string> InstalledPrinters()
        {
            var list = new List<string>();
            foreach (string name in PrinterSettings.InstalledPrinters)
                list.Add(name);
            return list;
        }

        public static string? DefaultPrinter()
        {
            string name = new PrinterSettings().PrinterName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }

        // Describes a "print to file" printer (Microsoft Print to PDF, XPS Document Writer, and any
        // other driver whose port prompts for a file). Extension/Kind drive our own save dialog.
        public readonly record struct FilePrinter(string Extension, string Kind);

        // A virtual printer that writes to a file raises its OWN save dialog from the print spooler,
        // asynchronously, AFTER PrintDocument.Print() has already returned — so we get no cancel signal
        // and can't report the outcome truthfully. We identify these by the Win32 port name (locale-
        // independent, unlike the display name) so we can intercept and drive the save ourselves.
        // Returns null for ordinary device printers (paper), where "sent to the spooler" is truthful.
        public static FilePrinter? DescribeIfFilePrinter(string printerName)
        {
            string? port = QueryPortName(printerName);
            if (port is null) return null;

            bool isFile =
                port.StartsWith("PORTPROMPT", StringComparison.OrdinalIgnoreCase) || // Print to PDF, XPS v4
                port.StartsWith("FILE:", StringComparison.OrdinalIgnoreCase) ||      // legacy "Print to File"
                port.StartsWith("XPSPort", StringComparison.OrdinalIgnoreCase);      // legacy XPS writer
            if (!isFile) return null;

            // Default extension/label by driver family. The driver decides the real byte format regardless
            // of the name we give the file; this only picks a sensible default extension for the dialog.
            if (Contains(printerName, "PDF"))
                return new FilePrinter("pdf", "PDF document");
            if (Contains(printerName, "XPS") || port.StartsWith("XPSPort", StringComparison.OrdinalIgnoreCase))
                return new FilePrinter("xps", "XPS document");
            return new FilePrinter("prn", "Print output");

            static bool Contains(string s, string sub) => s.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Rasterize each page and send it to the chosen printer. When outputFile is non-null the job is
        // directed to that file (PrintToFile), which also suppresses the spooler's own save dialog.
        // Throws on a printer/spooler failure.
        public static void Print(SkiaPdfRenderer.RenderDocument render, string printerName, int copies, string? outputFile = null)
        {
            using var doc = new PrintDocument();
            doc.PrinterSettings.PrinterName = printerName;
            doc.PrinterSettings.Copies = (short)Math.Clamp(copies, 1, 99);
            doc.DocumentName = string.IsNullOrWhiteSpace(render.DocumentName) ? "MangoWriter" : render.DocumentName;

            if (!string.IsNullOrEmpty(outputFile))
            {
                doc.PrinterSettings.PrintToFile = true;
                doc.PrinterSettings.PrintFileName = outputFile;
            }

            int pageIndex = 0;
            doc.PrintPage += (_, e) =>
            {
                byte[] png = SkiaPdfRenderer.RenderPagePng(render, pageIndex, PrintDpi / 72f);
                using (var ms = new MemoryStream(png))
                using (var img = Image.FromStream(ms))
                {
                    // Our rendered page is the full sheet (content already inset by the layout margins),
                    // so map the whole image onto the whole physical page.
                    var bounds = e.PageBounds; // hundredths of an inch
                    e.Graphics!.DrawImage(img, bounds);
                }

                pageIndex++;
                e.HasMorePages = pageIndex < render.PageCount;
            };

            doc.Print();
        }

        // --- winspool: read a printer's port name via GetPrinter level 2 ---------------------------

        private static string? QueryPortName(string printerName)
        {
            if (!OpenPrinter(printerName, out IntPtr h, IntPtr.Zero))
                return null;
            try
            {
                // Two-call pattern: first sizes the buffer, then fills it.
                GetPrinter(h, 2, IntPtr.Zero, 0, out int needed);
                if (needed <= 0)
                    return null;

                IntPtr buf = Marshal.AllocHGlobal(needed);
                try
                {
                    if (!GetPrinter(h, 2, buf, needed, out _))
                        return null;
                    var info = Marshal.PtrToStructure<PRINTER_INFO_2>(buf);
                    return info.pPortName;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { ClosePrinter(h); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PRINTER_INFO_2
        {
            public string pServerName;
            public string pPrinterName;
            public string pShareName;
            public string pPortName;
            public string pDriverName;
            public string pComment;
            public string pLocation;
            public IntPtr pDevMode;
            public string pSepFile;
            public string pPrintProcessor;
            public string pDatatype;
            public string pParameters;
            public IntPtr pSecurityDescriptor;
            public uint Attributes;
            public uint Priority;
            public uint DefaultPriority;
            public uint StartTime;
            public uint UntilTime;
            public uint Status;
            public uint cJobs;
            public uint AveragePPM;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")]
        private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetPrinterW")]
        private static extern bool GetPrinter(IntPtr hPrinter, int level, IntPtr pPrinter, int cbBuf, out int pcbNeeded);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr hPrinter);
    }
}
