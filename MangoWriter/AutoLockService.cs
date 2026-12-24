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
using Avalonia.Threading;

namespace MangoWriter
{
    // Locks the session after a period of user inactivity (ported from MWS AutoLockService). A 1s
    // DispatcherTimer compares the current time against the last input; MainWindow calls ResetIdle()
    // on any top-level keyboard/pointer activity (Avalonia tunneling handlers replace MWS's WinForms
    // IMessageFilter). Opt-in, persisted via AutoLockEnabled / AutoLockMinutes (same keys as MWS).
    public static class AutoLockService
    {
        private const string EnabledKey = "AutoLockEnabled";
        private const string MinutesKey = "AutoLockMinutes";

        public const int DefaultMinutes = 10;
        public const int MinMinutes = 1;
        public const int MaxMinutes = 120;

        private static DispatcherTimer? _timer;
        private static DateTime _lastInputUtc = DateTime.UtcNow;
        private static TimeSpan _timeout = TimeSpan.FromMinutes(DefaultMinutes);
        private static bool _enabled;

        private static Func<bool>? _isUnlocked; // true while the session is NOT locked
        private static Action? _performLock;

        public static bool IsEnabled => _enabled;

        // ---- lifecycle ----

        public static void Initialize(Func<bool> isUnlocked, Action performLock)
        {
            _isUnlocked = isUnlocked ?? throw new ArgumentNullException(nameof(isUnlocked));
            _performLock = performLock ?? throw new ArgumentNullException(nameof(performLock));

            if (_timer == null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _timer.Tick += (_, _) => OnTick();
            }

            if (ReadEnabled()) Enable(ReadMinutes()); // restore persisted setting
        }

        // ---- settings (shared with the configure dialog) ----

        public static bool ReadEnabled()
        {
            try { return string.Equals(AppSettings.Get(EnabledKey, SaveLocation.User), "true", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static int ReadMinutes()
        {
            try
            {
                if (int.TryParse(AppSettings.Get(MinutesKey, SaveLocation.User), out int m)) return Clamp(m);
            }
            catch { /* fall through */ }
            return DefaultMinutes;
        }

        // Persists the setting and starts/stops the idle timer to match.
        public static void Save(bool enabled, int minutes)
        {
            minutes = Clamp(minutes);
            AppSettings.Set(EnabledKey, enabled ? "true" : "false", SaveLocation.User);
            AppSettings.Set(MinutesKey, minutes.ToString(), SaveLocation.User);
            if (enabled) Enable(minutes); else Disable();
        }

        // ---- control ----

        public static void Enable(int minutes)
        {
            _timeout = TimeSpan.FromMinutes(Clamp(minutes));
            _lastInputUtc = DateTime.UtcNow;
            _enabled = true;
            _timer?.Start();
        }

        public static void Disable()
        {
            _enabled = false;
            _timer?.Stop();
        }

        // Any user activity defers the lock.
        public static void ResetIdle() => _lastInputUtc = DateTime.UtcNow;

        // The session just locked (manual or auto) — stop counting while locked.
        public static void NotifyLocked() => _timer?.Stop();

        // The session just unlocked — resume counting from now, if still enabled.
        public static void NotifyUnlocked()
        {
            if (!_enabled) return;
            _lastInputUtc = DateTime.UtcNow;
            _timer?.Start();
        }

        private static int Clamp(int m) => Math.Min(MaxMinutes, Math.Max(MinMinutes, m));

        private static void OnTick()
        {
            if (!_enabled || _isUnlocked == null || _performLock == null) return;
            if (!_isUnlocked()) return; // already locked

            if (DateTime.UtcNow - _lastInputUtc >= _timeout)
            {
                _timer?.Stop();   // prevent double-fire; the unlock path re-arms via NotifyUnlocked
                _performLock();
            }
        }
    }
}
