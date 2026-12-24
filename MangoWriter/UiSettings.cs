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
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace MangoWriter
{
    // Typed, UI-facing persisted state (window bounds, view preferences, recent documents), backed by
    // the Core AppSettings per-user JSON store. Every accessor is best-effort: a missing or malformed
    // value falls back to the supplied default rather than throwing, so a corrupt settings file never
    // blocks startup.
    internal static class UiSettings
    {
        private const SaveLocation Where = SaveLocation.User;
        private const int MaxRecent = 10;

        public struct WindowBounds
        {
            public double? Width;
            public double? Height;
            public int? X;
            public int? Y;
            public bool Maximized;
        }

        // ---------- window ----------

        public static WindowBounds LoadWindowBounds() => new()
        {
            Width = GetDouble("window.width"),
            Height = GetDouble("window.height"),
            X = GetInt("window.x"),
            Y = GetInt("window.y"),
            Maximized = GetBool("window.maximized", false),
        };

        // Null size/position values are left untouched (so a maximized close keeps the last normal size).
        public static void SaveWindowBounds(double? width, double? height, int? x, int? y, bool maximized)
        {
            if (width is { } w) Set("window.width", w.ToString("R", CultureInfo.InvariantCulture));
            if (height is { } h) Set("window.height", h.ToString("R", CultureInfo.InvariantCulture));
            if (x is { } ix) Set("window.x", ix.ToString(CultureInfo.InvariantCulture));
            if (y is { } iy) Set("window.y", iy.ToString(CultureInfo.InvariantCulture));
            Set("window.maximized", maximized ? "1" : "0");
        }

        // ---------- view preferences ----------

        public static bool WordWrap
        {
            get => GetBool("view.wordwrap", false);
            set => Set("view.wordwrap", value ? "1" : "0");
        }

        public static double FontSize
        {
            get => GetDouble("view.fontsize") ?? 14;
            set => Set("view.fontsize", value.ToString("R", CultureInfo.InvariantCulture));
        }

        // Default ON — the editor has shipped with line numbers visible.
        public static bool ShowLineNumbers
        {
            get => GetBool("view.linenumbers", true);
            set => Set("view.linenumbers", value ? "1" : "0");
        }

        // Empty = the editor's built-in default font.
        public static string FontFamily
        {
            get => AppSettings.Get("view.fontfamily", Where) ?? string.Empty;
            set => Set("view.fontfamily", value ?? string.Empty);
        }

        // ---------- page setup (shared by PDF export and, later, Print) ----------
        // Margins are stored in inches (the Page Setup UI unit); PageLayout converts to points.

        public static double PageMarginLeftInches
        {
            get => GetDouble("page.margin.left") ?? 1.0;
            set => Set("page.margin.left", value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static double PageMarginRightInches
        {
            get => GetDouble("page.margin.right") ?? 1.0;
            set => Set("page.margin.right", value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static double PageMarginTopInches
        {
            get => GetDouble("page.margin.top") ?? 1.0;
            set => Set("page.margin.top", value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static double PageMarginBottomInches
        {
            get => GetDouble("page.margin.bottom") ?? 1.0;
            set => Set("page.margin.bottom", value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static string PageHeader
        {
            get => AppSettings.Get("page.header", Where) ?? string.Empty;
            set => Set("page.header", value ?? string.Empty);
        }

        public static string PageFooter
        {
            get => AppSettings.Get("page.footer", Where) ?? string.Empty;
            set => Set("page.footer", value ?? string.Empty);
        }

        // ---------- recent documents (most-recent first) ----------

        // Whether opened documents are recorded in the Open Recent list. Default ON. Turning this off
        // (Admin -> Track Recent Files) also wipes the stored history (see MainWindow). NOTE: this is a
        // plain per-user preference in the user-writable store, not an enforced policy — a tamper-proof
        // admin/user split is a parked follow-up (see the todo heap).
        public static bool TrackRecent
        {
            get => GetBool("recent.track", true);
            set => Set("recent.track", value ? "1" : "0");
        }

        public static List<string> GetRecent()
        {
            string? json = AppSettings.Get("recent.files", Where);
            if (string.IsNullOrEmpty(json)) return new List<string>();
            try
            {
                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        public static void AddRecent(string path)
        {
            var list = GetRecent();
            list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, path);
            if (list.Count > MaxRecent) list.RemoveRange(MaxRecent, list.Count - MaxRecent);
            SaveRecent(list);
        }

        public static void RemoveRecent(string path)
        {
            var list = GetRecent();
            if (list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0)
                SaveRecent(list);
        }

        public static void ClearRecent() => SaveRecent(new List<string>());

        private static void SaveRecent(List<string> list) =>
            Set("recent.files", JsonSerializer.Serialize(list));

        // ---------- primitives ----------

        private static void Set(string key, string value)
        {
            try { AppSettings.Set(key, value, Where); }
            catch { /* a failed settings write must never break the editor */ }
        }

        private static double? GetDouble(string key)
        {
            string? s = AppSettings.Get(key, Where);
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        }

        private static int? GetInt(string key)
        {
            string? s = AppSettings.Get(key, Where);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;
        }

        private static bool GetBool(string key, bool fallback)
        {
            string? s = AppSettings.Get(key, Where);
            return s is null ? fallback : s == "1";
        }
    }
}
