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
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;

    public enum SaveLocation
    {
        User,
        Application
    }

    public static class AppSettings
    {
        public static string Get(string key, SaveLocation location)
        {
            var settings = LoadSettings(location);
            return settings.TryGetValue(key, out var value) ? value : null;
        }
        public static string Get(string key, SaveLocation location, string defaultValue)
        {
            var settings = LoadSettings(location);
            if (settings != null && settings.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
                return value;
            return defaultValue;
        }

        public static void Set(string key, string value, SaveLocation location)
        {
            var settings = LoadSettings(location);
            settings[key] = value;
            SaveSettings(location, settings);
        }

        private static Dictionary<string, string> LoadSettings(SaveLocation location)
        {
            try
            {
                string path = GetConfigPath(location);
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                        ?? new Dictionary<string, string>();
                }
            }
            catch
            {
                // Optionally log
            }

            return new Dictionary<string, string>();
        }

        private static void SaveSettings(SaveLocation location, Dictionary<string, string> settings)
        {
            try
            {
                string path = GetConfigPath(location);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new InvalidOperationException(
                    $"Failed to write config to '{location}'. Application-level settings may require elevated permissions.", ex);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to save settings to '{location}'.", ex);
            }
        }

        private static string GetConfigPath(SaveLocation location)
        {
            return location switch
            {
                SaveLocation.User => Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MangoWriter", "user.config.json"),
                SaveLocation.Application => Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "MangoWriter", "app.config.json"),
                _ => throw new ArgumentOutOfRangeException(nameof(location))
            };
        }

#if DEBUG
        public static void DeleteSettingsFile(SaveLocation location)
        {
            string path = GetConfigPath(location);
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex)
                {
                    throw new IOException($"Failed to delete settings file at '{path}'.", ex);
                }
            }
        }
#endif

    }
}
