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

// Lifted verbatim into MangoWriter.Core from the Windows edition's Utilities.cs, which bundled
// several unrelated types in one file. The MangoWriter.Errors types are pure (no UI) and belong in
// the engine; the UI-only members of that file (TooltipHelper, PromptForPassword, WhatsNewManager,
// BuildInfo, the MainForm partial) stay in the app.

namespace MangoWriter.Errors
{
    public enum MwErrorCode
    {
        UnsupportedVersion, BlobTooShort, HeaderTruncated,
        NeedsKeyfile, KeyfileHintMismatch, PasswordMissing, AadInvalid, AuthFailed, Unknown
    }

    public sealed class MwException : Exception
    {
        public MwErrorCode Code { get; }
        public string? Detail { get; }  // technical/context info for logs

        // Pluggable mapper (UI can override at startup for localization)
        public static Func<MwErrorCode, string> Friendly = code => code switch
        {
            MwErrorCode.UnsupportedVersion => "This document was created with a newer MangoWriter and can’t be opened by this copy.\n\n" +
                                              "Please update from mangowriter.net, then try again.",
            MwErrorCode.BlobTooShort or MwErrorCode.HeaderTruncated => "This file isn’t a valid MangoWriter document or is corrupted.",
            MwErrorCode.KeyfileHintMismatch => "The loaded key file doesn’t match this document.",
            MwErrorCode.NeedsKeyfile => "A key file is required to open this document.\n\nLoad your key file (Security → Load Keyfile) and try again.",
            MwErrorCode.PasswordMissing => "Enter your password to open this document.",
            MwErrorCode.AadInvalid => "This file appears corrupted.",
            MwErrorCode.AuthFailed => "Authentication failed.",
            _ => "An unexpected error occurred."
        };

        public MwException(MwErrorCode code, string? detail = null, Exception? inner = null)
            : base(Friendly(code), inner)
        {
            Code = code;
            Detail = detail;
        }
    }
}
