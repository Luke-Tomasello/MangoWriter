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

using System.Text.Json;

namespace MangoWriter
{
    public class ZoomManager
    {
        private readonly RichTextBox _textBox;
        private Font _baseFont;
        private float _zoomFactor;

        private const float MinZoom = 0.5f;
        private const float MaxZoom = 3.0f;
        private const float ZoomStep = 0.1f;
        private const string FontConfigKey = "EditorFont";

        public ZoomManager(RichTextBox textBox, Font fallbackFont)
        {
            _textBox = textBox ?? throw new ArgumentNullException(nameof(textBox));
            _baseFont = LoadFontFromConfig() ?? fallbackFont ?? SystemFonts.DefaultFont;
            _zoomFactor = 1.0f;
            ApplyZoom();
        }

        public void ZoomIn()
        {
            if (_zoomFactor + ZoomStep <= MaxZoom)
            {
                _zoomFactor += ZoomStep;
                ApplyZoom();
            }
        }

        public void ZoomOut()
        {
            if (_zoomFactor - ZoomStep >= MinZoom)
            {
                _zoomFactor -= ZoomStep;
                ApplyZoom();
            }
        }

        public void ResetZoom()
        {
            _zoomFactor = 1.0f;
            ApplyZoom();
        }

        public void SaveFontToConfig()
        {
            try
            {
                var fontInfo = new FontInfo { Name = _baseFont.Name, Size = _baseFont.Size };
                var json = JsonSerializer.Serialize(fontInfo);
                AppSettings.Set(FontConfigKey, json, SaveLocation.User);
            }
            catch { /* fail silently */ }
        }

        private Font LoadFontFromConfig()
        {
            try
            {
                var json = AppSettings.Get(FontConfigKey, SaveLocation.User);
                if (!string.IsNullOrEmpty(json))
                {
                    var fontInfo = JsonSerializer.Deserialize<FontInfo>(json);
                    if (fontInfo != null)
                        return new Font(fontInfo.Name, fontInfo.Size);
                }
            }
            catch { /* ignore and fallback */ }
            return null;
        }

        private void ApplyZoom()
        {
            float newSize = _baseFont.Size * _zoomFactor;
            _textBox.Font = new Font(_baseFont.FontFamily, newSize, _baseFont.Style);
        }

        private class FontInfo
        {
            public string Name { get; set; }
            public float Size { get; set; }
        }

        public Font BaseFont => _baseFont;
        public float ZoomFactor => _zoomFactor;
    }


    public static class FontHelper
    {
        public static Font LoadFontFromConfig(string key, Font fallback)
        {
            string fontSpec = AppSettings.Get(key, SaveLocation.User);
            if (!string.IsNullOrEmpty(fontSpec))
            {
                try
                {
                    string[] parts = fontSpec.Split('|');
                    if (parts.Length == 2 &&
                        float.TryParse(parts[1], out float size))
                    {
                        return new Font(parts[0], size);
                    }
                }
                catch { }
            }
            return fallback;
        }

        public static void SaveFontToConfig(string key, Font font)
        {
            if (font != null)
                AppSettings.Set(key, $"{font.Name}|{font.SizeInPoints}", SaveLocation.User);
        }
    }

}
