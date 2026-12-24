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
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using MangoWriter.Printing;
using MangoWriter.Rendering;

namespace MangoWriter
{
    // In-app Print Preview (File -> Print Preview). Renders the same pages the PDF/print path produces
    // (via SkiaPdfRenderer) onto an on-screen sheet, with page navigation, so preview == print. The
    // caller runs the print/preview password gate before opening this window.
    public partial class PrintPreviewDialog : Window
    {
        private const float RenderScale = 2.0f; // pixels per point — supersample for a crisp preview

        private SkiaPdfRenderer.RenderDocument? _render;
        private int _page;
        private Bitmap? _current;

        public PrintPreviewDialog()
        {
            InitializeComponent();
            PrevButton.Click += (_, _) => ShowPage(_page - 1);
            NextButton.Click += (_, _) => ShowPage(_page + 1);
            CloseButton.Click += (_, _) => Close();
        }

        public static async Task ShowAsync(Window owner, string content, PageLayout layout, string documentName)
        {
            var dlg = new PrintPreviewDialog();
            dlg._render = SkiaPdfRenderer.Layout(content, layout, documentName);
            // Display the sheet at its point dimensions; the 2x bitmap downscales into it for crispness.
            dlg.PageImage.Width = layout.PageWidth;
            dlg.PageImage.Height = layout.PageHeight;
            dlg.ShowPage(0);
            await dlg.ShowDialog(owner);
        }

        private void ShowPage(int index)
        {
            if (_render is null) return;
            _page = Math.Clamp(index, 0, _render.PageCount - 1);

            byte[] png = SkiaPdfRenderer.RenderPagePng(_render, _page, RenderScale);
            using var ms = new MemoryStream(png);
            var bmp = new Bitmap(ms);
            PageImage.Source = bmp;
            _current?.Dispose();
            _current = bmp;

            PageLabel.Text = $"Page {_page + 1} of {_render.PageCount}";
            PrevButton.IsEnabled = _page > 0;
            NextButton.IsEnabled = _page < _render.PageCount - 1;
        }
    }
}
