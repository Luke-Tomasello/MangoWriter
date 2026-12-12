/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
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