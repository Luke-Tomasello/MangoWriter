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
    public partial class MainForm
    {
        private void OnZoomIn(object sender, EventArgs e)
        {
            zoomManager.ZoomIn();
            UpdateStatusZoom(); // Optional: display current zoom in status bar
            lineNumberPanel?.Invalidate(); // Redraw line numbers after zoom
        }

        private void OnZoomOut(object sender, EventArgs e)
        {
            zoomManager.ZoomOut();
            UpdateStatusZoom();
            lineNumberPanel?.Invalidate(); // Redraw line numbers after zoom
        }

        private void OnZoomReset(object sender, EventArgs e)
        {
            zoomManager.ResetZoom();
            UpdateStatusZoom();
            lineNumberPanel?.Invalidate(); // Redraw line numbers after zoom
        }
        // Toggles line number panel visibility, updating width before display to prevent flicker.
        // Ensures correct panel width by calculating line starts and width, then setting SplitterDistance.
        private void OnShowLineNumbers(object sender, EventArgs e)
        {
            var item = (ToolStripMenuItem)sender;
            AppSettings.Set("ShowLineNumbers", item.Checked.ToString(), SaveLocation.User);
            if (item.Checked)
            {
                textBox.UpdateLineStarts();
                lineNumberPanel.UpdateWidth();
                splitContainer.SplitterDistance = lineNumberPanel.Width; // Set splitter width
                lineNumberPanel.Visible = true; // Show panel after width is set
                splitContainer.Panel1Collapsed = false;
                lineNumberPanel.Invalidate(); // Force redraw
            }
            else
            {
                splitContainer.Panel1Collapsed = true;
                lineNumberPanel.Visible = false;
                splitContainer.SplitterDistance = 0; // Reset splitter when hidden
            }
        }

        private void UpdateStatusZoom()
        {
            int zoomPercent = (int)(zoomManager.ZoomFactor * 100);
            SetZoomLabel(zoomPercent);
        }
    }
}