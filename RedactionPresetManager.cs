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

using MangoWriter.Search;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MangoWriter
{
    public interface IPresetHitProvider
    {
        void EnableRedaction(bool on);
        void EnableRule(string ruleId, bool enabled);
        bool HasAnyRuleEnabled { get; }
        bool HasAnyPresetRuleEnabled { get; }
        void SetLiteral(string text, bool matchCase, bool wholeWord, bool isRegex); // Updated signature
        List<(int index, int length, string ruleId)> FindAllHits(string text, bool matchCase, bool wholeWord, RichTextBox rtb, out string newText);

        // existing
        bool TryFindNextHit(string text, int from, bool forward, bool wholeWord, bool matchCase,
            out int index, out int length);

        // NEW: mode-aware (matches literal engine semantics)
        bool TryFindNextHit(string text, int from, SearchMode mode, int originalStart,
            bool matchCase, bool wholeWord,
            out int index, out int length);

        // OPTIONAL: if/when you want the winning rule id too
        bool TryFindNextHit(string text, int from, SearchMode mode, int originalStart,
            bool matchCase, bool wholeWord,
            out int index, out int length, out string ruleId);

        void UpdateSessionSpans(int start, int oldLength, string newText);
        string GetFriendlyName(string ruleId);
        void SetSurnames(IEnumerable<string> surnames); // canonicalize & enable pii.names if non-empty
        void ClearSurnames();                           // clear surname list (pii.names becomes inert)
        void ClearState();
    }

    public class RedactionPresetManager : IPresetHitProvider
    {
        public static RedactionPresetManager Instance { get; } = new RedactionPresetManager();
        private TextSearchLinewise _searcher = new TextSearchLinewise();
        private readonly object _surnamesLock = new();
        private string[] _surnames = Array.Empty<string>();   // Canonicalized, deduped, sorted
        private string _surnamesKey = "";                     // Canonical key to detect no-op updates
        private string _surnamesAlt = "";                     // Prebuilt alternation: (?i:Smith|Jones)
        private bool _hasWrapped;

        public void ClearState() => _hasWrapped = false;

        // Optional internal snapshot access for resolvers
        internal string[] SnapshotSurnames()
        {
            lock (_surnamesLock) return _surnames;
        }
        internal string GetSurnameAlternationOrEmpty()
        {
            lock (_surnamesLock) return _surnamesAlt;
        }

        private static (string[] list, string key, string alternation) CanonicalizeSurnames(IEnumerable<string> surnames)
        {
            if (surnames == null) return (Array.Empty<string>(), "", "");

            // Trim, drop empties, dedupe (case-insensitive), sort for stable key
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in surnames)
            {
                var s = raw?.Trim();
                if (!string.IsNullOrEmpty(s)) set.Add(s);
            }

            if (set.Count == 0) return (Array.Empty<string>(), "", "");

            var ordered = set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

            // Canonical key to detect identical inputs
            var key = string.Join("\n", ordered.Select(x => x.ToLowerInvariant()));

            // Build case-insensitive alternation once; resolver can reuse directly
            // Escaped to keep literal control over surnames.
            var alt = $"(?i:{string.Join("|", ordered.Select(Regex.Escape))})";

            return (ordered, key, alt);
        }

        public void SetSurnames(IEnumerable<string> surnames)
        {
            // Note: enabling/disabling "pii.names" is handled by the caller/UI toggle per your model.
            var (list, key, alt) = CanonicalizeSurnames(surnames);

            lock (_surnamesLock)
            {
                if (key == _surnamesKey) return; // no-op; identical list
                _surnames = list;
                _surnamesKey = key;
                _surnamesAlt = alt; // empty string when list is empty
            }

            System.Diagnostics.Debug.WriteLine(
                $"[Surnames] Set {(_surnames.Length)} item(s). Enabled={(_surnames.Length > 0)}.");
        }

        public void ClearSurnames()
        {
            lock (_surnamesLock)
            {
                _surnames = Array.Empty<string>();
                _surnamesKey = "";
                _surnamesAlt = "";
            }
            System.Diagnostics.Debug.WriteLine("[Surnames] Cleared.");
        }

        /// <summary>
        /// Enumerates (start,endExclusive) for each physical line in <paramref name="text"/>.
        /// Handles \r\n, \n, or trailing final line without newline.
        /// </summary>

        internal static IEnumerable<(int Start, int End)> EnumerateLines(string text)
        {
            if (text == null) yield break;
            foreach (var (start, line) in TextSearchLinewise.EnumeratePhysicalLines(text))
                yield return (start, start + (line?.Length ?? 0));
        }

        /// <summary>
        /// Line-slice "find next". Searches only within [lineStart, lineEnd).
        /// Returns global indices.
        /// </summary>
        internal bool TryFindNextHitInLineSlice(
string text,
int lineStart,
int lineEndExclusive,
int from,            // global index (may sit outside slice; we'll clamp)
bool forward,
bool matchCase,
bool wholeWord,
out int index,       // global index of winning hit
out int length,
out string ruleId)   // winning rule id
        {
            index = -1;
            length = 0;
            ruleId = string.Empty;

            if (string.IsNullOrEmpty(text) || !HasAnyRuleEnabled)
                return false;

            // Clamp slice
            if (lineStart < 0) lineStart = 0;
            if (lineEndExclusive > text.Length) lineEndExclusive = text.Length;
            if (lineEndExclusive <= lineStart) return false;

            int sliceLen = lineEndExclusive - lineStart;

            // Use a string for the slice to avoid capturing ref structs in lambdas
            string line = text.Substring(lineStart, sliceLen);

            // Local 'from' inside the slice
            int fromLocal = Math.Max(0, Math.Min(sliceLen, from - lineStart));

            // Base regex options for all rules
            var opts = RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (!matchCase) opts |= RegexOptions.IgnoreCase;

            // Priority index lookup (0 = highest). Unknown IDs => lowest.
            Func<string, int> prio = id =>
                PriorityIndex.TryGetValue(id, out var p) ? p : int.MaxValue;

            if (forward)
            {
                // FORWARD: pick the nearest hit with localIdx >= fromLocal
                var bestIdxGlobal = int.MaxValue;
                var bestLen = 0;
                string? bestRule = null;
                int bestPriority = int.MaxValue;

                ForEachEnabledRuleRegex(text, from, forward, matchCase, wholeWord, opts,
                    (rid, rx, timeoutMsOpt) =>
                    {
                        try
                        {
                            // micro-opt: check tag once per regex, not per match
                            var hasBareTag = Array.IndexOf(rx.GetGroupNames(), "__barename") >= 0;
                            var hasNameTag = Array.IndexOf(rx.GetGroupNames(), "__name") >= 0;

                            foreach (Match m in rx.Matches(line))
                            {
                                if (!m.Success) continue;

                                // Base match (line-relative)
                                int baseLocal = m.Index;
                                int baseLen = m.Length;
                                if (baseLen <= 0) continue;

                                // Decide lane & working span (line-relative)
                                int workLocal = baseLocal;
                                int workLen = baseLen;

                                // Prefer __name lane; else fall back to __barename; else raw
                                if (hasNameTag)
                                {
                                    var g = m.Groups["__name"];
                                    workLocal = g.Success ? g.Index : baseLocal;   // <-- FIX: no -lineStart
                                    workLen = g.Success ? g.Length : baseLen;

                                    int nameGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:FWD] __name IN  rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, nameGi, workLen)}\"");
                                    Debug.WriteLine($"[FindNext:FWD]  -> NamesPostProcessor(in) local={workLocal} len={workLen}");

                                    // Post-process ONLY for __name
                                    if (!NamesPostProcessor(line, workLocal, workLen, out int adjLocal, out int adjLen))
                                    {
                                        Debug.WriteLine($"[FindNext:FWD]  -> NamesPostProcessor(out) accept=false (REJECT)");
                                        continue;
                                    }

                                    workLocal = adjLocal;
                                    workLen = adjLen;

                                    int adjGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:FWD]  -> NamesPostProcessor(out) accept=true  local={workLocal} len={workLen} text=\"{Peek(text, adjGi, workLen)}\"");
                                }
                                else if (hasBareTag)
                                {
                                    var g = m.Groups["__barename"];
                                    workLocal = g.Success ? g.Index : baseLocal;   // <-- FIX: no -lineStart
                                    workLen = g.Success ? g.Length : baseLen;

                                    int bareGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:FWD] __barename rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, bareGi, workLen)}\"");

                                    bool collided = CheckCollision(text, bareGi, workLen, "pii.email", "pii.url");
                                    Debug.WriteLine($"[FindNext:FWD]  -> CheckCollision(email,url) => {collided}");
                                    if (collided)
                                    {
                                        Debug.WriteLine($"[FindNext:FWD]  -> SKIP bare hit due to overlap.");
                                        continue;
                                    }
                                }
                                else
                                {
                                    int rawGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:FWD] (raw) rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, rawGi, workLen)}\"");
                                }

                                // Forward search: only consider hits that START at/after the caret (line-relative)
                                if (workLocal < fromLocal)
                                {
                                    Debug.WriteLine($"[FindNext:FWD]  -> SKIP (starts before caret): start={workLocal} fromLocal={fromLocal}");
                                    continue;
                                }

                                int glbIdx = lineStart + workLocal;
                                int glbEnd = glbIdx + workLen;
                                if (glbIdx < lineStart || glbEnd > lineEndExclusive) continue;

                                int newLen = workLen;
                                int newPriority = prio(rid);

                                bool better =
                                    glbIdx < bestIdxGlobal ||
                                    (glbIdx == bestIdxGlobal && newPriority < bestPriority) ||
                                    (glbIdx == bestIdxGlobal && newPriority == bestPriority && newLen > bestLen) ||
                                    (glbIdx == bestIdxGlobal && newPriority == bestPriority && newLen == bestLen
                                     && string.Equals(bestRule, "pii.literal", StringComparison.OrdinalIgnoreCase)
                                     && !string.Equals(rid, "pii.literal", StringComparison.OrdinalIgnoreCase));

                                if (better)
                                {
                                    bestIdxGlobal = glbIdx;
                                    bestLen = newLen;
                                    bestRule = rid;
                                    bestPriority = newPriority;
                                    Debug.WriteLine($"[FindNext:FWD]  -> CANDIDATE set: idx={bestIdxGlobal} len={bestLen} rid={bestRule} prio={bestPriority}");
                                }
                            }
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            // skip rule on timeout
                        }
                    });

                if (bestRule is null) return false;
                index = bestIdxGlobal;
                length = bestLen;
                ruleId = bestRule;
                return true;
            }
            else
            {
                // Backward: pick rightmost END ≤ caret; break ties by priority, then length, then earlier start
                var bestEndLocal = -1;   // track end, not start
                var bestIdxLocal = -1;
                var bestLen = 0;
                string? bestRule = null;
                int bestPriority = int.MaxValue;

                ForEachEnabledRuleRegex(text, from, forward, matchCase, wholeWord, opts,
                    (rid, rx, timeoutMsOpt) =>
                    {
                        try
                        {
                            // micro-opt: check tag once per regex, not per match
                            var hasBareTag = Array.IndexOf(rx.GetGroupNames(), "__barename") >= 0;
                            var hasNameTag = Array.IndexOf(rx.GetGroupNames(), "__name") >= 0;

                            foreach (Match m in rx.Matches(line))
                            {
                                if (!m.Success) continue;

                                // Base match span (line-relative)
                                int baseLocal = m.Index;
                                int baseLen = m.Length;
                                if (baseLen <= 0) continue;

                                // Decide lane & working span (line-relative)
                                int workLocal = baseLocal;
                                int workLen = baseLen;

                                // Prefer __name lane; if absent, fall back to __barename lane
                                if (hasNameTag)
                                {
                                    var g = m.Groups["__name"];
                                    workLocal = g.Success ? g.Index : baseLocal;
                                    workLen = g.Success ? g.Length : baseLen;

                                    int nameGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:BKD] __name IN  rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, nameGi, workLen)}\"");
                                    Debug.WriteLine($"[FindNext:BKD]  -> NamesPostProcessor(in) local={workLocal} len={workLen}");

                                    // Post-process ONLY for __name
                                    if (!NamesPostProcessor(line, workLocal, workLen, out int adjLocal, out int adjLen))
                                    {
                                        Debug.WriteLine($"[FindNext:BKD]  -> NamesPostProcessor(out) accept=false (REJECT)");
                                        continue;
                                    }

                                    workLocal = adjLocal;
                                    workLen = adjLen;

                                    int adjGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:BKD]  -> NamesPostProcessor(out) accept=true  local={workLocal} len={workLen} text=\"{Peek(text, adjGi, workLen)}\"");
                                }
                                else if (hasBareTag)
                                {
                                    var g = m.Groups["__barename"];
                                    workLocal = g.Success ? g.Index : baseLocal;
                                    workLen = g.Success ? g.Length : baseLen;

                                    int bareGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:BKD] __barename rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, bareGi, workLen)}\"");

                                    // Exclusions ONLY for bare surname
                                    bool collided = CheckCollision(text, bareGi, workLen, "pii.email", "pii.url");
                                    Debug.WriteLine($"[FindNext:BKD]  -> CheckCollision(email,url) => {collided}");
                                    if (collided)
                                    {
                                        Debug.WriteLine($"[FindNext:BKD]  -> SKIP bare hit due to overlap.");
                                        continue;
                                    }
                                }
                                else
                                {
                                    // Neither tag present (unlikely with current design); use raw match
                                    int rawGi = lineStart + workLocal;
                                    Debug.WriteLine($"[FindNext:BKD] (raw) rid={rid} local={workLocal} len={workLen} text=\"{Peek(text, rawGi, workLen)}\"");
                                }

                                // Compute candidate end (line-relative) AFTER any adjustments
                                int candEndLocal = workLocal + workLen;

                                // Backward search: only consider hits that END at/before the caret
                                if (candEndLocal > fromLocal)
                                {
                                    Debug.WriteLine($"[FindNext:BKD]  -> SKIP (ends after caret): end={candEndLocal} fromLocal={fromLocal}");
                                    continue; // use <= if you want co-terminal to count
                                }

                                // Global bounds check
                                int candGi = lineStart + workLocal;
                                int candGe = candGi + workLen;
                                if (candGi < lineStart || candGe > lineEndExclusive) continue;

                                int newPriority = prio(rid);

                                // Rightmost-end-first, then priority, then length, then earlier start
                                bool better =
                                    (candEndLocal > bestEndLocal) ||
                                    (candEndLocal == bestEndLocal && newPriority < bestPriority) ||
                                    (candEndLocal == bestEndLocal && newPriority == bestPriority && workLen > bestLen) ||
                                    (candEndLocal == bestEndLocal && newPriority == bestPriority && workLen == bestLen && workLocal < bestIdxLocal);

                                if (better)
                                {
                                    bestEndLocal = candEndLocal;
                                    bestIdxLocal = workLocal;
                                    bestLen = workLen;
                                    bestRule = rid;
                                    bestPriority = newPriority;

                                    Debug.WriteLine($"[FindNext:BKD] -> CANDIDATE end={bestEndLocal} idx={lineStart + bestIdxLocal} len={bestLen} rid={bestRule} prio={bestPriority}");
                                }
                            }
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            // skip rule on timeout
                        }
                    });

                if (bestRule is null) return false;
                index = lineStart + bestIdxLocal;
                length = bestLen;
                ruleId = bestRule;
                return true;
            }
        }

        /// <summary>
        /// Enumerates (ruleId, Regex, timeoutMsOpt) for all enabled rules.
        /// For now this default stub does nothing until you wire it to your rule set.
        /// </summary>
        private void ForEachEnabledRuleRegex(
            string text,
            int from,
            bool forward,
            bool matchCase,
            bool wholeWord,
            RegexOptions baseOptions,
            Action<string, Regex, int?> visitor)
        {
            // compile options (case handled in options, as before)
            var opts = baseOptions;
            if (!matchCase) opts |= RegexOptions.IgnoreCase;

            foreach (var ruleId in GetEnabledRuleIdsInPriorityOrder())
            {
                if (!_resolvers.TryGetValue(ruleId, out var resolver))
                    continue;

                foreach (var (pattern, isValid, timeoutMsOpt) in resolver(forward, matchCase, wholeWord))
                {
                    if (!isValid || string.IsNullOrEmpty(pattern)) continue;

                    var timeoutMs = timeoutMsOpt ?? 250;

                    // Key uses 'pat' field name
                    var key = (ruleId, pattern, opts, wholeWord);

                    // Capture outer variables (remove 'static' on the lambda)
                    var rx = _rxCache.GetOrAdd(key, _ =>
                        new Regex(pattern, opts, TimeSpan.FromMilliseconds(timeoutMs)));

                    visitor(ruleId, rx, timeoutMsOpt);
                }
            }
        }

        // Priority comparer: return true if ridA outranks currentBest
        private bool HigherPriority(string ridA, string? currentBest)
        {
            if (currentBest is null) return true;
            if (ridA == currentBest) return false;

            int a = PriorityIndex.TryGetValue(ridA, out var ai) ? ai : int.MaxValue;
            int b = PriorityIndex.TryGetValue(currentBest, out var bi) ? bi : int.MaxValue;
            return a < b;
        }
        private bool IsLiteralOnlyEnabled()
        {
            lock (_enabledRules)
            {
                return _enabledRules.Count == 1 && _enabledRules.Contains("pii.literal");
            }
        }

        /// <summary>
        /// Returns all preset hits within a single line slice [lineStart, lineEnd).
        /// Phase 1: returns an empty list.
        /// </summary>
        internal List<(int index, int length, string ruleId)> FindAllHitsInLine(
string text,
int lineStart,
int lineEndExclusive,
bool matchCase,
bool wholeWord)
        {
            var results = new List<(int index, int length, string ruleId)>();

            if (string.IsNullOrEmpty(text) || lineEndExclusive <= lineStart || !HasAnyRuleEnabled)
                return results;

            int sliceLen = lineEndExclusive - lineStart;
            string line = text.Substring(lineStart, sliceLen);

            var opts = RegexOptions.CultureInvariant | RegexOptions.Multiline;
            if (!matchCase) opts |= RegexOptions.IgnoreCase;

            // Collect all matches from enabled rules within this slice
            var all = new List<(int idx, int len, string rid)>();

            ForEachEnabledRuleRegex(text, lineStart, /*forward*/ true, matchCase, wholeWord, opts,
                (rid, rx, _timeoutMs) =>
                {

                    // ── Inside your existing try { ... } block ───────────────────────────────────────
                    try
                    {
                        // micro-opt: check tags once per regex, not per match
                        var hasBareTag = Array.IndexOf(rx.GetGroupNames(), "__barename") >= 0;
                        var hasNameTag = Array.IndexOf(rx.GetGroupNames(), "__name") >= 0;

                        foreach (Match m in rx.Matches(line))
                        {
                            if (!m.Success) continue;

                            // Base match span (line-relative)
                            int baseLocal = m.Index;
                            int baseLen = m.Length;
                            if (baseLen <= 0) continue;

                            // ── __name lane (WITH NamesPostProcessor) ───────────────────────
                            if (hasNameTag)
                            {
                                var g = m.Groups["__name"];
                                int nameLocal = g.Success ? g.Index : baseLocal;   // <-- no -lineStart
                                int nameLen = g.Success ? g.Length : baseLen;

                                int nameGi = lineStart + nameLocal;
                                Debug.WriteLine($"[FindAll] bare? NO   rid={rid} at {nameGi} len={nameLen} text=\"{Peek(text, nameGi, nameLen)}\"");
                                Debug.WriteLine($"[FindAll]  -> NamesPostProcessor(in) local={nameLocal} len={nameLen}");

                                // Post-process ONLY for __name
                                if (NamesPostProcessor(line, nameLocal, nameLen, out int adjLocal, out int adjLen))
                                {
                                    int adjGi = lineStart + adjLocal;
                                    int adjGe = adjGi + adjLen;

                                    Debug.WriteLine($"[FindAll]  -> NamesPostProcessor(out) accept=true local={adjLocal} len={adjLen} text=\"{Peek(text, adjGi, adjLen)}\"");

                                    if (adjGi >= lineStart && adjGe <= lineEndExclusive && adjLen > 0)
                                    {
                                        all.Add((adjGi, adjLen, rid));
                                        Debug.WriteLine($"[FindAll]  -> ADD name hit rid={rid} at {adjGi} len={adjLen}");
                                    }
                                    else
                                    {
                                        Debug.WriteLine($"[FindAll]  -> SKIP name hit (bounds check failed).");
                                    }
                                }
                                else
                                {
                                    Debug.WriteLine($"[FindAll]  -> NamesPostProcessor(out) accept=false (REJECT).");
                                }
                            }
                            // ── __barename lane (NO post-processor) ─────────────────────────
                            else if (hasBareTag)
                            {
                                var g = m.Groups["__barename"];
                                int bareLocal = g.Success ? g.Index : baseLocal;   // <-- no -lineStart
                                int bareLen = g.Success ? g.Length : baseLen;

                                int bareGi = lineStart + bareLocal;
                                Debug.WriteLine($"[FindAll] bare? YES  rid={rid} at {bareGi} len={bareLen} text=\"{Peek(text, bareGi, bareLen)}\"");

                                bool collided = CheckCollision(text, bareGi, bareLen, "pii.email", "pii.url");
                                Debug.WriteLine($"[FindAll]  -> CheckCollision(email,url) => {collided}");
                                if (collided)
                                {
                                    Debug.WriteLine($"[FindAll]  -> SKIP bare hit due to overlap.");
                                    continue;
                                }

                                int bareGe = bareGi + bareLen;
                                if (bareGi >= lineStart && bareGe <= lineEndExclusive && bareLen > 0)
                                {
                                    all.Add((bareGi, bareLen, rid));
                                    Debug.WriteLine($"[FindAll]  -> ADD bare hit rid={rid} at {bareGi} len={bareLen}");
                                }
                                else
                                {
                                    Debug.WriteLine($"[FindAll]  -> SKIP bare hit (bounds check failed).");
                                }
                            }
                            else
                            {
                                // Neither group present (unlikely with current design)
                                int gi = lineStart + baseLocal;
                                Debug.WriteLine($"[FindAll] (raw) rid={rid} at {gi} len={baseLen} text=\"{Peek(text, gi, baseLen)}\"");
                                all.Add((gi, baseLen, rid));
                            }
                        }
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        Debug.WriteLine($"[FindAll]  -> Regex timeout for rid={rid} on current slice; skipping.");
                    }

                });

            if (all.Count == 0) return results;

            // Sort left→right; ties resolved by priority (higher wins), then longer span
            all.Sort((a, b) =>
            {
                int c = a.idx.CompareTo(b.idx);
                if (c != 0) return c;
                // Higher priority first on same start
                c = HigherPriority(a.rid, b.rid) ? -1 : (HigherPriority(b.rid, a.rid) ? 1 : 0);
                if (c != 0) return c;
                return b.len.CompareTo(a.len);
            });

            // De-dupe overlaps within the line:
            // Keep non-overlapping, and on same-start overlaps we already preferred higher priority.
            int lastEnd = -1;
            foreach (var h in all)
            {
                if (h.idx >= lastEnd)
                {
                    results.Add((h.idx, h.len, h.rid));
                    lastEnd = h.idx + h.len;
                }
                else
                {
                    // Overlap with previous accepted range → skip (previous is earlier or higher priority)
                }
            }

            return results;
        }

        // Line-relative in/out; no side effects.
        // Later this will: (1) strip salutations, (2) enforce harmony.
        // NamesPostProcessor — ONLY used for __name hits.
        // Input/Output are line-relative. Returns true to ACCEPT (with adjusted local/len), false to REJECT.

        private bool NamesPostProcessor(string line, int local, int len, out int newLocal, out int newLen)
        {
            newLocal = local;
            newLen = len;
            int startOff;
            int endOff;

            // --- 1) Guard and initial salutation strip ---
            if (len <= 0 || local < 0 || local + len > line.Length)
            {
                Debug.WriteLine($"[NPP] reject: bad span local={local} len={len}");
                return false;
            }

            ReadOnlySpan<char> span = line.AsSpan(local, len);

            static bool TryStripSalutation(ReadOnlySpan<char> s, out int advance)
            {
                advance = 0;
                int i = 0;
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i >= s.Length) return false;

                static bool MatchWord(ReadOnlySpan<char> s, int i, string word, bool allowColon, out int j)
                {
                    j = i;
                    if (s.Length - i < word.Length) return false;
                    if (!s.Slice(i, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase)) return false;
                    j += word.Length;
                    if (allowColon && j < s.Length && s[j] == ':') j++;
                    if (j < s.Length && char.IsWhiteSpace(s[j])) return true;
                    return false;
                }

                int j;
                if (MatchWord(s, i, "to", allowColon: false, out j) ||
                    MatchWord(s, i, "dear", allowColon: false, out j) ||
                    MatchWord(s, i, "attn", allowColon: false, out j) ||
                    MatchWord(s, i, "re", allowColon: true, out j) ||
                    MatchWord(s, i, "for", allowColon: false, out j))
                {
                    while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                    advance = j;
                    return advance > 0 && advance < s.Length;
                }
                return false;
            }

            if (TryStripSalutation(span, out int adv))
            {
                newLocal += adv;
                newLen -= adv;
                if (newLen <= 0)
                {
                    Debug.WriteLine($"[NPP] reject: all salutation, nothing left");
                    return false;
                }
                span = line.AsSpan(newLocal, newLen);
                Debug.WriteLine($"[NPP] stripped salutation: +{adv} -> local={newLocal} len={newLen}");
            }

            // Right-Gravity: if the next token after the current span is a Surname, pull the start left to include First/Middle,
            // extend end through the Surname, then include approved suffixes (e.g., MD, PC) but skip roles/city/state (suffixes beat 2-letter states).
            ApplySurnameRightGravity(line, ref newLocal, ref newLen);

            // 🔧 keep view & counters in sync
            span = line.AsSpan(newLocal, newLen);
            int spanLen = span.Length;
            int i = 0;                 // or: p = Math.Min(p, spanLen);  (if p existed already)
            // if s0/e0 were computed before, recompute them relative to the new span

            while (i < spanLen)
            {
                char c = span[i];
                if (char.IsLetter(c)) { i++; continue; }
                if ((c == '\'' || c == '’' || c == '-' || c == '‐' || c == '–' || c == '—') &&
                    i + 1 < spanLen && char.IsLetter(span[i + 1]))
                { i += 2; continue; }
                if (c == '.'
                    && i > 0
                    && char.IsLetter(span[i - 1])
                    && (i == 1 || !char.IsLetter(span[i - 2])))
                {
                    i++;
                    continue;
                }
                break;
            }

            // --- 2) Harmony & Suffix check ---
            static int Classify(ReadOnlySpan<char> t)
            {
                if (t.Length == 2 && char.IsLetter(t[0]) && t[1] == '.')
                    return char.IsUpper(t[0]) ? 4 : 5;
                if (t.Equals("St.", StringComparison.OrdinalIgnoreCase) || t.Equals("St", StringComparison.OrdinalIgnoreCase))
                    return 1;
                int letters = 0, uppers = 0, lowers = 0;
                for (int k = 0; k < t.Length; k++)
                {
                    char c = t[k];
                    if (char.IsLetter(c))
                    {
                        letters++;
                        if (char.IsUpper(c)) uppers++; else if (char.IsLower(c)) lowers++;
                    }
                }
                if (letters == 0) return 0;
                if (char.IsLetter(t[0]) && char.IsUpper(t[0]) && lowers >= 1) return 1;
                if (uppers == letters) return 2;
                if (lowers == letters) return 3;
                return 0;
            }

            var toks = new List<(int off, int end, int style)>();
            {
                int p = 0;
                while (p < newLen)
                {
                    while (p < newLen && !char.IsLetter(span[p])) p++;
                    if (p >= newLen) break;

                    int s0 = p;
                    p++;
                    while (p < newLen)
                    {
                        char c = span[p];
                        if (char.IsLetter(c)) { p++; continue; }
                        if ((c == '\'' || c == '’' || c == '-' || c == '‐' || c == '–' || c == '—') &&
                            p + 1 < newLen && char.IsLetter(span[p + 1]))
                        {
                            p += 2; continue;
                        }
                        if (c == '.' && p == s0 + 1) { p++; }
                        break;
                    }
                    int e0 = p;
                    var t = span.Slice(s0, e0 - s0);
                    int style = Classify(t);
                    toks.Add((s0, e0, style));
                }
            }

            if (toks.Count == 0)
            {
                Debug.WriteLine($"[NPP] reject: no tokens");
                return false;
            }

            // --- Suffix detection logic ---
            int lastTokIdx = toks.Count - 1;
            var lastTok = toks[lastTokIdx];
            string lastTokText = span.Slice(lastTok.off, lastTok.end - lastTok.off).ToString();

            string canonicalSuffix = lastTokText.Replace(".", "").ToUpperInvariant();

            //if (NamesLexicon.SuffixTokens.Contains(canonicalSuffix))

            // sets used for suffix handling
            var requiresCommaSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                                        { "PC","P C","PLLC","LLC","LLP","CPA","MD","PHD","ESQ","CFA","PE","PA","JD","DDS","DO","DVM" }
            ;
            var generationalSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                                       { "JR","SR","II","III","IV" }
            ;

            bool IsComma(char c) => c == ',' || c == '，';
            bool IsSuffixCanon(string canon) => NamesLexicon.SuffixTokens.Contains(canon);

            if (IsSuffixCanon(canonicalSuffix))
            {
                bool hasComma = false;
                int checkPos = lastTok.off - 1;
                while (checkPos >= 0 && char.IsWhiteSpace(span[checkPos]))
                {
                    checkPos--;
                }
                if (checkPos >= 0 && IsComma(span[checkPos]))
                {
                    hasComma = true;
                }

                //bool requiresComma = requiresCommaSet.Contains(canonicalSuffix);
                bool requiresComma = requiresCommaSet.Contains(canonicalSuffix);

                //bool validSuffixContext = (requiresComma && hasComma) || (!requiresComma && toks.Count >= 2);
                // (3) require ≥2 core tokens before suffix if comma isn't required
                bool validSuffixContext = (requiresComma && hasComma) || (!requiresComma && toks.Count >= 2);

                if (validSuffixContext)
                {
                    //int nameToksCount = lastTokIdx;
                    //if (nameToksCount >= 1) // Ensure at least a surname before the suffix
                    int nameToksCount = lastTokIdx;
                    if (nameToksCount >= 2) // (3) ensure at least first/middle + surname before suffix
                    {
                        startOff = toks[0].off;
                        endOff = toks[lastTokIdx].end; // end at current (in-span) suffix token

                        // (1) extend to the right to capture a suffix chain: ", MD, PhD"
                        int absStart = newLocal + startOff;
                        int absEnd = newLocal + endOff; // absolute end in 'line'
                        int scan = absEnd;
                        while (scan < line.Length)
                        {
                            // skip whitespace
                            int p = scan; while (p < line.Length && char.IsWhiteSpace(line[p])) p++;
                            // optional comma (first suffix may require; later typically also present)
                            bool hadCommaHere = (p < line.Length && IsComma(line[p]));
                            if (hadCommaHere) { p++; while (p < line.Length && char.IsWhiteSpace(line[p])) p++; }

                            // parse suffix token letters/dots
                            int t0 = p, t1 = t0;
                            while (t1 < line.Length && (char.IsLetter(line[t1]) || line[t1] == '.')) t1++;
                            if (t1 == t0) break; // no token
                            string tokCanon = line.AsSpan(t0, t1 - t0).ToString().Replace(".", "").ToUpperInvariant();
                            if (!IsSuffixCanon(tokCanon)) break;

                            // require comma for non-generational suffixes
                            bool req = requiresCommaSet.Contains(tokCanon);
                            bool ok = (!req && (generationalSet.Contains(tokCanon) || hadCommaHere)) || (req && hadCommaHere);
                            if (!ok) break;

                            // accept this suffix and continue to look for more
                            scan = t1;
                        }

                        newLocal = /* absStart computed above */ absStart;   // = newLocal + startOff
                        newLen = scan - absStart;
                        Debug.WriteLine($"[NPP] accept: full name with suffix chain. New span: '{line.Substring(newLocal, newLen)}'");
                        return true;
                    }
                }
            }
            // (4) Peek-right: initial match ends at surname; see if a suffix chain follows and attach it
            // Only attempt if we have ≥2 core tokens already
            {
                int absSpanEnd = newLocal + newLen;
                // scan ", SUFFIX (, SUFFIX)*" to the right of the current span
                int p = absSpanEnd; int scan = p; bool any = false;
                while (scan < line.Length)
                {
                    // whitespace
                    while (scan < line.Length && char.IsWhiteSpace(line[scan])) scan++;
                    bool hadComma = (scan < line.Length && IsComma(line[scan]));
                    if (hadComma) { scan++; while (scan < line.Length && char.IsWhiteSpace(line[scan])) scan++; }

                    // token
                    int t0 = scan, t1 = t0;
                    while (t1 < line.Length && (char.IsLetter(line[t1]) || line[t1] == '.')) t1++;
                    if (t1 == t0) break;
                    string tokCanon = line.AsSpan(t0, t1 - t0).ToString().Replace(".", "").ToUpperInvariant();
                    if (!IsSuffixCanon(tokCanon)) break;

                    bool req = requiresCommaSet.Contains(tokCanon);
                    bool ok = (!req && (generationalSet.Contains(tokCanon) || hadComma)) || (req && hadComma);
                    if (!ok) break;

                    scan = t1; any = true;
                }

                if (any && toks.Count >= 2)
                {
                    startOff = toks[0].off;
                    endOff = toks[lastTokIdx].end; // surname end (in-span)
                    var absStart2 = newLocal + startOff;  // note: newLocal already includes any salutation trim
                    newLocal = absStart2;
                    newLen = scan - absStart2;
                    Debug.WriteLine($"[NPP] accept: attached trailing suffix chain after surname. New span: '{line.Substring(newLocal, newLen)}'");
                    return true;
                }
            }

            // --- Fallback to original harmony check if no valid suffix was found ---
            int target = lastTok.style;
            if (target == 0)
            {
                Debug.WriteLine($"[NPP] reject: surname token is mixed/other");
                return false;
            }

            static bool StyleMatches(int style, int target)
            {
                if (style == 4) return (target == 1 || target == 2);
                if (style == 5) return (target == 3);
                if (target == 1) return (style == 1);
                return style == target;
            }

            int startTok = lastTokIdx;
            while (startTok - 1 >= 0 && StyleMatches(toks[startTok - 1].style, target))
                startTok--;

            int keptCount = lastTokIdx - startTok + 1;

            if (keptCount < 2)
            {
                Debug.WriteLine($"[NPP] reject: <2 tokens after harmony (kept={keptCount})");
                return false;
            }

            startOff = toks[startTok].off;
            endOff = toks[lastTokIdx].end;

            newLocal = newLocal + startOff;
            newLen = endOff - startOff;

            Debug.WriteLine($"[NPP] accept: local={newLocal} len={newLen} tokens={keptCount} targetStyle={target}");
            return true;
        }
        /// ApplySurnameRightGravity
        /// Anchors the current span to the next Surname on the RIGHT and clamps the name:
        ///   • Snapshots surnames, builds a hyphen/apostrophe-aware alternation, and finds the next Surname token after (start+len).
        ///   • If found, extends the END to that surname, then retro-pulls up to two NameWords on the LEFT (First + optional Middle),
        ///     skipping light punctuation and stopping at blockers/roles/city-state/hard boundaries (.?!:;).
        ///   • Afterwards, consumes APPROVED SUFFIXES to the right of the surname (e.g., MD/PC/Esq/Jr). Approved suffixes take precedence
        ///     over 2-letter state heuristics (so "MD" the credential is included; "TX", "CA" as address tokens are not).
        ///   • Monotonic & idempotent: only moves START/END to the right; never crosses hard boundaries or line breaks.
        ///   • No match → no change. Caller should rebuild `span` after this and replace the **entire** match (not subgroups).
        /// Complexity: O(tokens) on the line; safe for line-by-line scanning.
        private void ApplySurnameRightGravity(string line, ref int start, ref int len)
        {
            var surnames = SnapshotSurnames();                     // fyi: string[] SnapshotSurnames()
            if (surnames.Length == 0 || string.IsNullOrEmpty(line) || len <= 0) return;

            const string AP = "[\'\u2019\u2018\u02BC\u2032\u00B4]";
            const string HY = "[-\u2010\u2011\u2012\u2013\u2014\u2212]";
            var alt = BuildSurnameAlt(surnames, AP, HY);           // your length-desc + atomic (?>…) builder
            var surnameRe = new Regex(@"\b" + alt + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            int s = start;
            int e = start + len;

            // ---- 1) Find next word after current end; if it's a surname, extend 'e' to it
            int i = SkipCommaSpace(line, e);
            if (!TryReadWord(line, i, out var wStart, out var wEnd)) return;
            if (!surnameRe.IsMatch(line.AsSpan(wStart, wEnd - wStart).ToString())) return;
            e = wEnd; // extend through surname

            // ---- 2) Retro-pull up to two NameWords on the left (First and optional Middle)
            int pulled = 0;
            int k = wStart;
            while (k > 0 && pulled < 2)
            {
                if (!TryReadPrevWord(line, k, out var pStart, out var pEnd, out bool hard))
                    break;
                if (hard) break;

                var tok = line.AsSpan(pStart, pEnd - pStart).ToString();
                if (IsBlocker(tok) || IsRoleWord(tok) || IsCityStateish(tok)) break;

                if (IsNameWord(tok))
                {
                    s = pStart;
                    pulled++;
                    k = pStart;
                    continue;
                }
                break;
            }

            // ---- 3) Optionally consume approved suffixes to the right of the surname
            int j = e;
            while (true)
            {
                j = SkipCommaSpace(line, j);
                if (!TryReadWord(line, j, out var sStart, out var sEnd)) break;
                var suf = line.AsSpan(sStart, sEnd - sStart).ToString();
                if (IsApprovedSuffix(suf) && !IsCityStateish(suf)) { e = sEnd; j = sEnd; continue; }
                break;
            }

            start = s;
            len = Math.Max(0, e - s);
        }

        // ---------------- helpers (intentionally simple & self-contained) ----------------
        private static int SkipCommaSpace(string s, int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == ',' || c == '“' || c == '”' || c == '"' || c == '\'') { i++; continue; }
                break;
            }
            return i;
        }

        private static bool TryReadWord(string s, int i, out int wStart, out int wEnd)
        {
            wStart = wEnd = i;
            while (wStart < s.Length && !IsWordChar(s[wStart])) wStart++;
            if (wStart >= s.Length) return false;
            wEnd = wStart;
            while (wEnd < s.Length && IsWordChar(s[wEnd])) wEnd++;
            return wEnd > wStart;
        }

        private static bool TryReadPrevWord(string s, int i, out int wStart, out int wEnd, out bool hardBoundary)
        {
            wStart = wEnd = i;
            hardBoundary = false;
            int k = i - 1;
            while (k >= 0 && IsLightPunctOrSpace(s[k])) k--;
            if (k >= 0 && IsHardBoundary(s[k])) { hardBoundary = true; return true; }
            if (k < 0 || !IsWordChar(s[k])) return false;

            wEnd = k + 1;
            while (k >= 0 && IsWordChar(s[k])) k--;
            wStart = k + 1;
            return true;
        }

        private static bool IsWordChar(char c)
        {
            // letters plus common hyphens/apostrophes and dot for initials
            return char.IsLetter(c)
                || c == '.'
                || c == '-' || c == '\u2010' || c == '\u2011' || c == '\u2012' || c == '\u2013' || c == '\u2014' || c == '\u2212'
                || c == '\'' || c == '\u2019' || c == '\u2018' || c == '\u02BC' || c == '\u2032' || c == '\u00B4';
        }

        private static bool IsLightPunctOrSpace(char c)
            => c == ' ' || c == '\t' || c == ',' || c == '"' || c == '\'' || c == '“' || c == '”' || c == '(' || c == ')';

        private static bool IsHardBoundary(char c) => c == '.' || c == '?' || c == '!' || c == ':' || c == ';';

        private static bool IsNameWord(string tok)
        {
            if (string.IsNullOrEmpty(tok)) return false;
            // Particles allowed in lower-case; otherwise require initial capital
            var lowerParticles = new HashSet<string>(StringComparer.Ordinal) { "de", "da", "di", "du", "del", "van", "von", "al", "bin", "st", "st." };
            if (lowerParticles.Contains(tok)) return true;
            var ch = tok[0];
            return char.IsLetter(ch) && char.IsUpper(ch); // simple & fast heuristic
        }

        private static bool IsBlocker(string tok)
        {
            tok = tok.ToLowerInvariant();
            return tok is "and" or "or" or "but" or "that" or "which" or "who" or "whose" or "is" or "was" or "were";
        }

        private static bool IsRoleWord(string tok)
        {
            tok = tok.ToLowerInvariant();
            return tok is "trustee" or "executor" or "executrix" or "attorney" or "agent" or "director" or "president" or "chair" or "dean" or "partner" or "guardian";
        }

        private static bool IsCityStateish(string tok)
        {
            // Minimal guard: 2-letter all-caps (state) or 5-digit ZIP
            if (tok.Length == 2 && tok[0] >= 'A' && tok[0] <= 'Z' && tok[1] >= 'A' && tok[1] <= 'Z') return true;
            if (tok.Length == 5 && tok.All(char.IsDigit)) return true;
            return false;
        }

        private static bool IsApprovedSuffix(string tok)
        {
            // Normalize dots and case
            var norm = tok.Replace(".", "", StringComparison.Ordinal).ToUpperInvariant();
            return norm is "JR" or "SR" or "II" or "III" or "IV" or "MD" or "PHD" or "ESQ" or "PC" or "LLC" or "CPA" or "RN";
        }

        // ── TryFindNextHit: line-by-line router (stub) ─────────────────────────────
        // This only orchestrates per-line calls. Real per-line work happens in
        // TryFindNextHitInLineSlice(...) from Phase 1 (currently a no-op).
        private bool TryFindNextHit_Linewise(
            string text,
            int from,
            bool forward,
            bool matchCase,
            bool wholeWord,
            out int index,
            out int length,
            out string ruleId)
        {
            // Default stub output
            index = -1;
            length = 0;
            ruleId = string.Empty;

            // Short-circuits
            if (string.IsNullOrEmpty(text)) return false;
            if (!HasAnyRuleEnabled) return false;

            // Find current line boundaries from 'from'
            int currLineStart = 0, currLineEnd = text.Length;
            foreach (var (s, e) in EnumerateLines(text))
            {
                if (from >= s && from <= e) { currLineStart = s; currLineEnd = e; break; }
            }

            if (forward)
            {
                // 1) Current line tail [from .. currLineEnd)
                if (TryFindNextHitInLineSlice(text, currLineStart, currLineEnd, from, forward, matchCase, wholeWord, out index, out length, out ruleId))
                    return true;

                // 2) Subsequent lines
                bool afterCurrent = false;
                foreach (var (s, e) in EnumerateLines(text))
                {
                    if (!afterCurrent)
                    {
                        if (s == currLineStart && e == currLineEnd) { afterCurrent = true; }
                        continue;
                    }
                    if (TryFindNextHitInLineSlice(text, s, e, s, true, matchCase, wholeWord, out index, out length, out ruleId))
                        return true;
                }

                // 3) Wrap behavior (handled by the dialog’s Full Document mode; linewise router
                // deliberately does NOT wrap here—keep logic centralized in the caller).
                return false;
            }
            else
            {
                // BACKWARD:
                // 1) Current line head [currLineStart .. from)
                if (TryFindNextHitInLineSlice(text, currLineStart, currLineEnd, from, false, matchCase, wholeWord, out index, out length, out ruleId))
                    return true;

                // 2) Previous lines (reverse)
                // Build the line index list once
                var lines = new List<(int s, int e)>();
                foreach (var (s, e) in EnumerateLines(text)) lines.Add((s, e));

                // Find current line index
                int currIdx = 0;
                for (int i = 0; i < lines.Count; i++)
                {
                    var (s, e) = lines[i];
                    if (from >= s && from <= e) { currIdx = i; break; }
                }

                // 1) Current line head [currLineStart .. from)
                if (TryFindNextHitInLineSlice(text, currLineStart, currLineEnd, from, /*forward*/ false,
                        matchCase, wholeWord, out index, out length, out ruleId))
                    return true;

                // 2) Previous lines only (above the current line), in reverse order
                for (int i = currIdx - 1; i >= 0; i--)
                {
                    var (s, e) = lines[i];
                    if (TryFindNextHitInLineSlice(text, s, e, e, /*forward*/ false,
                            matchCase, wholeWord, out index, out length, out ruleId))
                        return true;
                }

                // 3) No wrap here — the dialog’s “Full Document” pass will handle wrapping.
                return false;

            }
        }

        // Small cache to avoid recompiles during a session
        private readonly ConcurrentDictionary<(string ruleId, string pat, RegexOptions opts, bool wholeWord), Regex> _rxCache
            = new();

        // compute enabled rule IDs in priority order
        private IEnumerable<string> GetEnabledRuleIdsInPriorityOrder()
        {
            // Snapshot enabled rules under lock (assumes _enabledRules is a collection of string ruleIds)
            HashSet<string> enabledSnapshot;
            lock (_enabledRules)
            {
                enabledSnapshot = new HashSet<string>(_enabledRules);
            }

            // Preserve global priority order while filtering to enabled ones
            foreach (var rid in PriorityOrder) // e.g., List<string> with SSN > Address > ...
            {
                if (enabledSnapshot.Contains(rid))
                    yield return rid;
            }
        }

        // resolver table
        private readonly Dictionary<string, Func<bool, bool, bool, IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)>>> _resolvers;

        public RedactionPresetManager()
        {
            _resolvers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["pii.ssn"] = ResolveSsnPatterns,
                ["pii.phone"] = ResolvePhonePatterns,
                ["pii.email"] = ResolveEmailPatterns,
                ["pii.addr_us"] = ResolveAddressPatterns,
                ["pii.datetime"] = ResolveDateTimePatterns,
                ["pii.url"] = ResolveUrlPatterns,
                ["pii.names"] = ResolveNamesPatterns,   // reads _hasSurnames/_surnameAlt*
                ["pii.literal"] = (forward, matchCase, wholeWord) => new[] { ("", false, (int?)null) }
            };
        }

        private static readonly string[] PriorityOrder = new[]
        {
                "pii.ssn",
                "pii.phone",
                "pii.email",
                "pii.addr_us",
                "pii.datetime",
                "pii.url",
                "pii.names",
                "pii.literal"
            };

        /// <summary>
        /// Priority comparer used when two matches start at the same index.
        /// Returns <c>true</c> if <paramref name="ridA"/> outranks <paramref name="currentBest"/>.
        /// Priority is defined solely by <see cref="PriorityOrder"/> (earlier = higher).
        /// Unknown rule IDs are treated as lowest priority.
        /// </summary>
        private static readonly Dictionary<string, int> PriorityIndex =
            PriorityOrder
                .Select((id, idx) => new { id, idx })
                .ToDictionary(x => x.id, x => x.idx, StringComparer.OrdinalIgnoreCase);

        private readonly List<(int start, int end)> _sessionConsumedSpans = new List<(int, int)>();
        private string _lastDocumentHash;

        public void UpdateSessionSpans(int start, int oldLength, string newText)
        {
            lock (_sessionConsumedSpans)
            {
                string newHash = newText.GetHashCode().ToString();
                if (_lastDocumentHash != newHash)
                {
                    _sessionConsumedSpans.Clear();
                    _lastDocumentHash = newHash;
                }
                if (oldLength > 0)
                {
                    _sessionConsumedSpans.RemoveAll(s => s.start >= start && s.start < start + oldLength);
                    _sessionConsumedSpans.Add((start, start + oldLength));
                }
            }
        }

        #region Resolvers
        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveSsnPatterns(bool forward, bool matchCase, bool wholeWord)
        {
            // SSA-aware SSN:
            // - Area: no 000, 666, or 9xx
            // - Group: no 00
            // - Serial: no 0000
            // - Separators: either the same hyphen OR space throughout, or none
            yield return (
                @"(?!(?:000|666|9\d\d))\d{3}(?<sep>[- ])?(?!(?:00))\d{2}(?(sep)\k<sep>)(?!(?:0000))\d{4}",
                true, null
            );

            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolvePhonePatterns(bool forward, bool matchCase, bool wholeWord)
        {
            // Optional +1 with an optional space/dot/hyphen after it
            const string CC = @"(?:\+?1[\s.\-]?)?";

            // (212)555-1212  |  (212) 555-1212  |  +1 (212) 555-1212  |  ext/x/# allowed
            yield return (CC + @"\(\d{3}\)\s?\d{3}[\s.\-]\d{4}(?:\s*(?:ext\.?|x|#)\s*\d{1,5})?(?=$|[^\w])", true, null);

            // 212-555-1212  |  212.555.1212  |  212 555 1212  | (+1 variants)  |  ext/x/# allowed
            yield return (CC + @"\d{3}[\s.\-]\d{3}[\s.\-]\d{4}(?:\s*(?:ext\.?|x|#)\s*\d{1,5})?(?=$|[^\w])", true, null);

            // 5551234567  |  +1 5551234567  (bare 10-digit; disallow 11+ by (?!\d))
            yield return (CC + @"\d{10}(?!\d)", true, null);

            // ---- OPTIONAL / CONSERVATIVE LOCAL 7-DIGIT (dash mandatory) ---------------------------
            // Matches: 555-1212  (optionally with "ext/x/# 1234")
            // FP guards:
            //   - Not the tail of a 10-digit form:  (?<!\d{3}-)(?<!\d{3}\.)(?<!\d{3} )
            //   - Not ZIP+4 tail:                   (?<!\d{5}-)
            //   - Not embedded in an alnum token:   (?<![A-Za-z0-9]) ... (?![A-Za-z0-9])
            //
            // Keep this rule LAST so full 10-digit formats take priority and we avoid duplicate hits.
            // Case-insensitive cue; accepts "Tel.", "Phone:", "mobile", etc.
            // Uses non-word guards instead of \b so "Tel." works.
            const string PhoneCue = @"(?i:(?<!\w)(?:tel\.?|telephone|phone|call|mobile|cell|fax)(?!\w)[:\s]*)";

            // 7-digit core with FP guards (dash mandatory)
            const string Local7Core =
                @"(?<!\d{5}-)(?<!\d{3}-)(?<!\d{3}\.)(?<!\d{3} )" +   // not ZIP+4 or 10-digit tail
                @"(?<![A-Za-z0-9])[2-9]\d{2}-\d{4}(?![A-Za-z0-9])";  // isolated 7-digit local

            // Optional extension (case-insensitive for "ext")
            const string ExtOpt = @"(?:\s*(?i:(?:ext\.?|x|#))\s*\d{1,5})?";

            // Keep LAST so 10-digit formats win first.
            yield return (PhoneCue + Local7Core + ExtOpt, true, null);

            // -------------------------------------------------------------------------------------

            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveAddressPatterns(bool forward, bool matchCase, bool wholeWord)
        {
            // Abbrev: keep patterns small & maintainable (specific → general)
            const string Dir = @"(?i:(?:N|S|E|W|NE|NW|SE|SW)\.?)";
            const string Unit = @"(?i:(?:Apt|Suite|Ste|Unit|#)\s*[A-Za-z0-9\-]+)";
            const string Token = @"[A-Za-z0-9][A-Za-z0-9'.\-]*";

            // Right-side gating to avoid dragging prose/closers into the match
            const string Tail = @"(?=(?:[ \t]+\S|[ \t]*\p{P}|[ \t]*(?:\r?\n|$)))";

            // Street suffixes (abbr or full), case-insensitive
            const string SufAbbr = @"(?i:(?:St|Ave|Blvd|Rd|Ln|Dr|Ct|Cir|Pl|Pkwy|Ter|Way|Hwy|Trl|Sq)\.?)";
            const string SufFull = @"(?i:(?:Street|Avenue|Boulevard|Road|Lane|Drive|Court|Circle|Place|Parkway|Terrace|Way|Highway|Trail|Square))";
            const string Suffix = @"(?:" + SufAbbr + @"|" + SufFull + @")";

            // City / State / ZIP
            const string City = @"[A-Za-z][A-Za-z .'\-]*";
            const string StateAbbr =
                @"(?:AL|AK|AS|AZ|AR|CA|CO|CT|DC|DE|FL|GA|GU|HI|IA|ID|IL|IN|KS|KY|LA|MA|MD|ME|MI|MN|MO|MP|MS|MT|NC|ND|NE|NH|NJ|NM|NV|NY|OH|OK|OR|PA|PR|RI|SC|SD|TN|TX|UM|UT|VA|VI|VT|WA|WI|WV|WY)";
            const string StateFull =
                @"(?:Alabama|Alaska|American\s+Samoa|Arizona|Arkansas|California|Colorado|Connecticut|Delaware|District\s+of\s+Columbia|Florida|Georgia|Guam|Hawaii|Idaho|Illinois|Indiana|Iowa|Kansas|Kentucky|Louisiana|Maine|Maryland|Massachusetts|Michigan|Minnesota|Mississippi|Missouri|Montana|Nebraska|Nevada|New\s+Hampshire|New\s+Jersey|New\s+Mexico|New\s+York|North\s+Carolina|North\s+Dakota|Northern\s+Mariana\s+Islands|Ohio|Oklahoma|Oregon|Pennsylvania|Puerto\s+Rico|Rhode\s+Island|South\s+Carolina|South\s+Dakota|Tennessee|Texas|Utah|Vermont|Virginia|Virgin\s+Islands|Washington|West\s+Virginia|Wisconsin|Wyoming)";
            const string State = @"(?i:(?:" + StateAbbr + ")|(?:" + StateFull + "))";
            const string Zip = @"\d{5}(?:-\d{4})?";

            // Start-of-span guard: house number not immediately preceded by letter/number/_/dot
            const string LeftBoundary = @"(?<![\p{L}\p{Nd}_.])";

            // Street core: number + (optional leading dir) + 1–5 name tokens + suffix + (optional trailing dir)  ← NEW
            const string StreetCore =
                LeftBoundary + @"\d{1,6}\b"
                + @"\s+(?:" + Dir + @"\s+)?"
                + @"(?:" + Token + @"(?:\s+" + Token + @"){0,4})"
                + @"\s+" + Suffix
                + @"(?:\s+" + Dir + @")?"; // ← NEW: allow trailing directional (e.g., "Ave NW")

            // FAST full address: require comma after street, then optional unit, City, State, [ZIP], then Tail
            yield return (
                StreetCore
                + @"\s*,\s*"
                + @"(?:" + Unit + @"\s+)?"    // unit before city
                + City + @"\s*,\s*"
                + State + @"(?:\s+" + Zip + @")?"
                + Tail,
                true, 250
            );

            // Full street → City, State [ZIP] (allow optional period/comma after suffix + optional unit) + Tail  ← TAIL ADDED
            yield return (
                StreetCore
                + @"\.?,?\s*(?:" + Unit + @")?\s*,\s*"
                + City + @"\s*,\s*"
                + State + @"(?:\s+" + Zip + @")?"
                + Tail,                          // ← added for symmetry/boundary safety
                true, 300
            );

            // Variant with optional comma between street and city + Tail
            yield return (
                StreetCore
                + @"\.?,?\s*(?:" + Unit + @")?\s*(?:,\s*)?"
                + City + @"\s*,\s*"
                + State + @"(?:\s+" + Zip + @")?"
                + Tail,
                true, 250
            );

            // P.O. Box with city/state
            yield return (
                @"(?i:P\.?\s*O\.?\s*Box)\s+\d+\s*,\s*"
                + City + @"\s*,\s*"
                + State + @"(?:\s+" + Zip + @")?"
                + Tail,
                true, 200
            );

            // City, State [ZIP] — single-line (address block line)
            yield return (
                @"^\s*" + City + @"\s*,\s*" + State + @"(?:\s+" + Zip + @")?\s*$",
                true, 180
            );

            // Street only (no city/state tail)
            const string CityStateTail = City + @"\s*,\s*" + State + @"(?:\s+" + Zip + @")?";
            yield return (
                StreetCore
                + @"(?!\s*,\s*(?:" + Unit + @"\s+)?" + CityStateTail + @")"
                + @"[.,]?(?:\s+(?:" + Unit + @"))?"
                + Tail,
                true, 200
            );

            // P.O. Box only
            yield return (@"(?i:P\.?\s*O\.?\s*Box)\s+\d+" + Tail, true, 150);

            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveNamesPatterns(
    bool forward, bool matchCase, bool wholeWord)
        {
            var list = SnapshotSurnames();
            if (list.Length == 0) { yield return ("", false, null); yield break; }

            const string WS = @"[ \t]+";
            string AP = NamesLexicon.APClass;
            string HY = NamesLexicon.HYClass;

            // Block definite article at the *first* name piece
            string ArticleThe = @"(?i:the)";
            string NotArticleTheAtStart = @"(?!\b" + ArticleThe + @"\b)";

            const string LeftBoundary = @"(?<![\p{L}\p{Nd}])";
            const string Tail = @"(?=(?:[ \t]+\w|[ \t]*\p{P}|[ \t]*(?:\r?\n|$)))";
            const string NotPOBox = @"(?!O\.\s*Box\b)(?!P\.?\s*O\.?\s*Box\b)";

            string SuffixAfterName = NamesLexicon.BuildSuffixRegex();
            string StateAbbr = NamesLexicon.BuildStateAbbrRegex();

            string TitleWordCS = @"(?-i:[A-Z][a-z]{2,})";
            string NotCityState =
                @"(?:(?=\s*,\s*" + SuffixAfterName + @"\b)|(?!\s*,\s*(?:" + StateAbbr + @"\b)))";

            string HonorificCore = @"(?:" + string.Join("|", NamesLexicon.Honorifics) + @")\.?";

#if false
            // Builds a robust surname alternation for redaction.
            // - Normalizes punctuation in each token by replacing hyphens/apostrophes with the
            //   provided char classes (hyClass/apClass), so ASCII/Unicode variants all match.
            // - De-duplicates case-insensitively and sorts tokens longest-first so specific forms
            //   (e.g., "tomasello-triant") are tried before bases ("tomasello").
            // - Wraps the alternation in an atomic group (?> … ) to prevent backtracking to
            //   shorter alts once a longer one fits.
            // Returns a pattern like: (?>tomasello[‐-–—-]triant|tomasello|liu|wu).
            // Use with word boundaries and replace the full match ($&). Prefer IgnoreCase + CultureInvariant.

            static string BuildSurnameAlt(IEnumerable<string> tokens, string apClass, string hyClass)
            {
                // 1) Normalize → pattern piece
                static string Norm(string raw, string ap, string hy)
                {
                    return Regex.Escape(raw)
                        // dashes: ASCII -, hyphen, non-breaking hyphen, figure, en, em, minus
                        .Replace("-", hy).Replace("\u2010", hy).Replace("\u2011", hy)
                        .Replace("\u2012", hy).Replace("\u2013", hy).Replace("\u2014", hy).Replace("\u2212", hy)
                        // apostrophes/quotes: ASCII ', right/left, modifier letter, prime, acute
                        .Replace("'", ap).Replace("\u2019", ap).Replace("\u2018", ap)
                        .Replace("\u02BC", ap).Replace("\u2032", ap).Replace("\u00B4", ap);
                }

                // 2) Build list with raw + normalized; dedupe case-insensitively by raw
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var items = new List<(string raw, string pat)>();
                foreach (var t in tokens)
                {
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    if (!seen.Add(t)) continue;
                    items.Add((t, Norm(t, apClass, hyClass)));
                }

                // 3) Sort longest-first (so hyphenated beats base); stable on tie
                items.Sort((a, b) => b.raw.Length.CompareTo(a.raw.Length));

                // 4) Join and make atomic to prevent backtracking to the shorter alt
                var alt = string.Join("|", items.ConvertAll(x => x.pat));
                return $"(?>{alt})";
            }
#endif
            string surnameAlt = "(?:" + BuildSurnameAlt(list, AP, HY) + ")";
            if (surnameAlt == "(?:)") { yield return ("", false, null); yield break; }

            const string SaintMid = @"st\.?";
            const string Initial = @"[A-Za-z]\.";
            string NameWord = @"\p{L}{2,}(?:(?:" + AP + @"|" + HY + @")\p{L}{2,})?";
            string NamePiece = @"(?:" + NameWord + "|" + Initial + "|" + SaintMid + @")";

            // ---- NEW: Prefer NamePiece + Surname + Surname (two adjacent surnames) ----
            string NamePlusTwoSurnames = NotArticleTheAtStart + NamePiece + WS + surnameAlt + WS + surnameAlt;

            string ChainTwoSurnamesCore =
                LeftBoundary + NotPOBox +
                @"(?<__name>" + NamePlusTwoSurnames + @"(?:\s*,\s*" + SuffixAfterName + @")?)" +
                NotCityState + Tail;

            string HonorificChainTwoSurnames =
                LeftBoundary + NotPOBox +
                @"(?<__name>" + HonorificCore + WS + NamePlusTwoSurnames + @"(?:\s*,\s*" + SuffixAfterName + @")?)" +
                NotCityState + Tail;

            // ---- NEW: Alias token and rules: First (Alias) Surname (with quotes/parens/brackets) ----
            string AliasToken =
                @"(?:" +
                    @"\(\s*" + NameWord + @"\s*\)" + "|" +   // (Alias)
                    @"\[\s*" + NameWord + @"\s*\]" + "|" +   // [Alias]
                    "“" + NameWord + "”" + "|" +             // “Alias”
                    @"""" + NameWord + @"""" + "|" +         // "Alias"
                    "‘" + NameWord + "’" + "|" +             // ‘Alias’
                    "'" + NameWord + "'" +                   // 'Alias'
                @")";

            string HonorificAlias =
                LeftBoundary + NotPOBox +
                @"(?<__name>" +
                    HonorificCore + WS + NotArticleTheAtStart + NameWord + WS + AliasToken + WS + surnameAlt +
                    @"(?:\s*,\s*" + SuffixAfterName + @")?" +
                @")" +
                NotCityState + Tail;

            string AliasMiddle =
                LeftBoundary + NotPOBox +
                @"(?<__name>" +
                    NotArticleTheAtStart + NameWord + WS + AliasToken + WS + surnameAlt +
                    @"(?:\s*,\s*" + SuffixAfterName + @")?" +
                @")" +
                NotCityState + Tail;

            // ---- Existing shapes (kept) ---------------------------------------------
            string ThreePiece = NotArticleTheAtStart + NamePiece + WS + NamePiece + WS + surnameAlt;
            string TwoPiece = NotArticleTheAtStart + NamePiece + WS + surnameAlt;
            string SaintBranch = NotArticleTheAtStart + NameWord + WS + SaintMid + WS + surnameAlt;

            string TwoToThreeEndingWithSurname =
                @"(?:" +
                    SaintBranch + "|" +
                    @"(?=" + ThreePiece + @")" + ThreePiece + "|" +
                    TwoPiece + @"(?!\s+(?:" + NamePiece + WS + @")?" + surnameAlt + @")" +
                @")";

            const string NameTag = "__name";
            const string BareTag = "__barename";

            string NotCodeAfter = @"(?!\s*" + HY + @"(?=\w*?\d)\w{1,6}\b)";

            string HonorificMulti =
                LeftBoundary + NotPOBox +
                @"(?<" + NameTag + @">" +
                    HonorificCore + WS + TwoToThreeEndingWithSurname +
                    @"(?:\s*,\s*" + SuffixAfterName + @")?" +
                @")" +
                NotCityState + Tail;

            string TwoToThreeCore =
                LeftBoundary + NotPOBox +
                @"(?<" + NameTag + @">" +
                    TwoToThreeEndingWithSurname +
                    @"(?:\s*,\s*" + SuffixAfterName + @")?" +
                @")" +
                NotCityState + Tail;

            string HonorificSingle =
                LeftBoundary + NotPOBox +
                @"(?<" + NameTag + @">" +
                    HonorificCore + WS + surnameAlt +
                @")" +
                NotCityState + Tail;

            string BareSurname =
                LeftBoundary + NotPOBox +
                @"(?<" + BareTag + @">" + surnameAlt + @")" +
                NotCityState + NotCodeAfter + Tail;

            // ─── Yield in precedence order ───
            yield return (HonorificChainTwoSurnames, true, 300);
            yield return (ChainTwoSurnamesCore, true, 220);

            yield return (HonorificAlias, true, 260);
            yield return (AliasMiddle, true, 240);

            yield return (HonorificMulti, true, 300);
            yield return (TwoToThreeCore, true, 200);
            yield return (HonorificSingle, true, 200);
            yield return (BareSurname, true, 100);

            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveEmailPatterns(bool forward, bool matchCase, bool wholeWord)
        {
            const string NotBeforeLocal = @"(?<![A-Za-z0-9._%+-])";
            const string Label = @"[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?"; // no leading/trailing '-'
            const string Domain = @"(?:" + Label + @"\.)+" + @"[A-Za-z]{2,63}";

            // Short: x@y.io
            yield return (NotBeforeLocal + @"[A-Za-z0-9]@" + Domain, true, null);

            // Standard: john.doe+tag@example.co.uk (no consecutive dots in local)
            yield return (NotBeforeLocal
                          + @"[A-Za-z0-9](?![A-Za-z0-9._%+-]*\.\.)"   // forbid ".." in local
                          + @"(?:[A-Za-z0-9._%+-]*[A-Za-z0-9])?@"
                          + Domain, true, null);

            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveDateTimePatterns(
    bool forward, bool matchCase, bool wholeWord)
        {
            // ── Common atoms ──
            const string WB = @"(?<![\p{L}\p{Nd}])"; // left boundary (not letter/digit)
            const string Tail = @"(?=(?:[ \t]+\w|[ \t]*\p{P}|[ \t]*(?:\r?\n|$)))";

            // Month names (no trailing \. here; add it per rule)
            const string MonthCore =
                @"(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)";

            // 3-letter month (for hyphenated ‘25-Apr-1989’ style)
            const string MonthAbbr = @"(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)";

            // Day / Year
            const string Day = @"(?:[12]\d|3[01]|0?[1-9])(?:st|nd|rd|th)?";
            const string Year4 = @"\d{4}";
            const string YearMW = @"(?:\d{4}|[’']\d{2})"; // 4-digit or apostrophized 2-digit (’89 / '89)

            // Times
            const string AmPm = @"(?:(?:[AaPp])\.?M\.?)";
            const string Time12 = @"(?:0?[1-9]|1[0-2]):[0-5]\d(?::[0-5]\d)?\s*" + AmPm;
            const string Time24 = @"(?:[01]?\d|2[0-3]):[0-5]\d(?::[0-5]\d(?:\.\d{1,6})?)?";
            const string TimeAny = @"(?:" + Time12 + @"|" + Time24 + @")";

            // ISO helpers
            const string IsoDate = @"\d{4}-(?:0[1-9]|1[0-2])-(?:0[1-9]|[12]\d|3[01])";
            const string Offset = @"(?:[+\-−](?:0[0-9]|1[0-4])(?::[0-5]\d|[0-5]\d)|[Zz])";

            // Guards
            // Don’t allow bare AM/PM immediately after a pure date (e.g., "April 25, 1989 PM")
            const string NotBareAmPmAfter = @"(?!\s*(?:AM|PM|A\.M\.|P\.M\.|am|pm|a\.m\.|p\.m\.)\b)";
            // Don’t allow an immediate extra slash after numeric dates (reject "…/1989/14:30")
            const string NotSlashAfter = @"(?!/)";

            // ── Verbal: Month-first ──
            yield return (
                WB + @"(?i:" + MonthCore + @")\.?\s+" + Day + @",?\s*" + YearMW + NotBareAmPmAfter +
                @"(?:\s+" + TimeAny + @")?" + Tail,
                true, null
            );

            // ── Verbal: Day-first ──
            yield return (
                WB + Day + @"\s+(?i:" + MonthCore + @")\.?,?\s*" + YearMW + NotBareAmPmAfter +
                @"(?:\s+" + TimeAny + @")?" + Tail,
                true, null
            );

            // ── Verbal: Year-first ──
            yield return (
                WB + Year4 + @"\s+(?i:" + MonthCore + @")\.?\s+" + Day + NotBareAmPmAfter +
                @"(?:\s+" + TimeAny + @")?" + Tail,
                true, null
            );

            // ── Hyphenated with alpha month: DD-MMM-YYYY (optional time) ──
            yield return (
                WB + Day + @"-(?i:" + MonthAbbr + @")-" + Year4 + NotBareAmPmAfter +
                @"(?:\s+" + TimeAny + @")?" + Tail,
                true, null
            );

            // ── Numeric: US MM/DD/YY(YY) (optional time), no trailing slash ──
            yield return (
                WB + @"(?:0?[1-9]|1[0-2])[-/](?:0?[1-9]|[12]\d|3[01])[-/](?:\d{4}|\d{2})" +
                NotBareAmPmAfter + @"(?:\s+" + TimeAny + @")?" + NotSlashAfter + Tail,
                true, null
            );

            // ── Numeric: EU DD/MM/YYYY (optional time), no trailing slash ──
            yield return (
                WB + @"(?:0?[1-9]|[12]\d|3[01])[-/](?:0?[1-9]|1[0-2])[-/]\d{4}" +
                NotBareAmPmAfter + @"(?:\s+" + TimeAny + @")?" + NotSlashAfter + Tail,
                true, null
            );

            // ── Numeric: Year-first with slashes YYYY/MM/DD (optional time) ──
            yield return (
                WB + Year4 + @"/(?:0[1-9]|1[0-2])/(?:0[1-9]|[12]\d|3[01])" +
                NotBareAmPmAfter + @"(?:\s+" + TimeAny + @")?" + NotSlashAfter + Tail,
                true, null
            );

            // ── ISO 8601:
            //     • With 'T' → require offset/Z.
            //     • With space → allow time with/without offset.
            yield return (
                WB +
                @"(?:" +
                    // Date only
                    IsoDate +
                    // Space + time (optional), offset optional after space-separated time
                    @"(?:\s" + Time24 + @"(?:" + Offset + @")?)?" +
                    // OR: 'T' + time + REQUIRED offset/Z
                    @"|" + IsoDate + @"T" + Time24 + Offset +
                @")" +
                Tail,
                true, null
            );

            // Terminator
            yield return ("", false, null);
        }

        private IEnumerable<(string Pattern, bool IsValid, int? TimeoutMs)> ResolveUrlPatterns(bool forward, bool matchCase, bool wholeWord)
        {
            // ── Building blocks (careful to avoid runaway backtracking and false positives) ──
            const string LB = @"(?<![\p{L}\p{Nd}@])"; // not preceded by letter/digit/@ (avoids email local-part)
            const string RB = @"(?=$|\s|[)\]}>.,;:!?\u2014\u2013])"; // whitespace or common trailing punctuations

            // DNS label (1–63 chars), overall host must have at least one dot and end with TLD.
            const string HostLabel = @"[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";
            const string Tld = @"(?:xn--[A-Za-z0-9-]{2,59}|[A-Za-z]{2,63})";
            string Domain = @"(?:" + HostLabel + @"\.)+" + Tld;              // e.g., sub.example.com
            string DomainCI = @"(?i:" + Domain + @")";                          // hostnames are case-insensitive

            // IPv4 (kept simple and safe)
            const string IPv4 = @"(?:(?:25[0-5]|2[0-4]\d|1\d{2}|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d{2}|[1-9]?\d)){3})";

            const string PortOpt = @"(?::\d{1,5})?";
            // Path/query/fragment: stop at whitespace or obvious terminators; avoid quotes/angle/parens/brackets.
            const string PathOpt = @"(?:/[^\s<>\)""'\]}]*)?";

            // ── Patterns, ordered from most specific to least ──

            // 1) Scheme URLs: http(s)://host[:port][/path]
            //    Case-insensitive scheme + host, negative lookbehind for '@' (don’t match inside emails).
            string pScheme =
                LB + @"(?i:https?://)" + @"(?:" + DomainCI + "|" + IPv4 + @")" + PortOpt + PathOpt;

            // 2) www.-prefixed URLs without explicit scheme
            string pWww =
                LB + @"(?i:www\.)" + DomainCI + PortOpt + PathOpt;

            // 3) Bare domain + required path (reduces false positives like plain “example.com” in prose)
            string pBareWithPath =
                LB + @"(?!@)" + DomainCI + @"/" + @"[^\s<>\)""'\]}]*";

            // 4) Bare domain only (conservative: require a right boundary so we don’t eat trailing punctuation)
            string pBareOnly =
                LB + @"(?!@)" + DomainCI + RB;

            // Emit with sane timeouts. We keep them separate (not one giant alternation) for perf & clarity.
            yield return (pScheme, true, 200);
            yield return (pWww, true, 200);
            yield return (pBareWithPath, true, 200);
            yield return (pBareOnly, true, 150);

            // End sentinel
            yield return ("", false, null);
        }

        #endregion Resolvers

        // Builds a robust surname alternation for redaction.
        // - Normalizes punctuation in each token by replacing hyphens/apostrophes with the
        //   provided char classes (hyClass/apClass), so ASCII/Unicode variants all match.
        // - De-duplicates case-insensitively and sorts tokens longest-first so specific forms
        //   (e.g., "tomasello-triant") are tried before bases ("tomasello").
        // - Wraps the alternation in an atomic group (?> … ) to prevent backtracking to
        //   shorter alts once a longer one fits.
        // Returns a pattern like: (?>tomasello[‐-–—-]triant|tomasello|liu|wu).
        // Use with word boundaries and replace the full match ($&). Prefer IgnoreCase + CultureInvariant.

        public static string BuildSurnameAlt(IEnumerable<string> tokens, string apClass, string hyClass)
        {
            // 1) Normalize → pattern piece
            static string Norm(string raw, string ap, string hy)
            {
                return Regex.Escape(raw)
                    // dashes: ASCII -, hyphen, non-breaking hyphen, figure, en, em, minus
                    .Replace("-", hy).Replace("\u2010", hy).Replace("\u2011", hy)
                    .Replace("\u2012", hy).Replace("\u2013", hy).Replace("\u2014", hy).Replace("\u2212", hy)
                    // apostrophes/quotes: ASCII ', right/left, modifier letter, prime, acute
                    .Replace("'", ap).Replace("\u2019", ap).Replace("\u2018", ap)
                    .Replace("\u02BC", ap).Replace("\u2032", ap).Replace("\u00B4", ap);
            }

            // 2) Build list with raw + normalized; dedupe case-insensitively by raw
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<(string raw, string pat)>();
            foreach (var t in tokens)
            {
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (!seen.Add(t)) continue;
                items.Add((t, Norm(t, apClass, hyClass)));
            }

            // 3) Sort longest-first (so hyphenated beats base); stable on tie
            items.Sort((a, b) => b.raw.Length.CompareTo(a.raw.Length));

            // 4) Join and make atomic to prevent backtracking to the shorter alt
            var alt = string.Join("|", items.ConvertAll(x => x.pat));
            return $"(?>{alt})";
        }
        private readonly HashSet<string> _enabledRules = new(StringComparer.OrdinalIgnoreCase);
        private bool _redactionOn;

        private const string LiteralRulePrefix = "literal:";
        private string _litText = null;
        private bool _litMatchCase = false;
        private bool _litWholeWord = false;
        private bool _litIsRegex = false; // New field for regex mode

        private static readonly Dictionary<string, string> _friendly = new(StringComparer.OrdinalIgnoreCase)
        {
            ["pii.ssn"] = "SSN",
            ["pii.phone"] = "Phone",
            ["pii.addr_us"] = "Address",
            ["pii.names"] = "Name",
            ["pii.email"] = "Email Address",
            ["pii.datetime"] = "Date & Time",
            ["pii.url"] = "URL",
            ["pii.literal"] = "Literal Text"
        };

        // Single source of truth
        private static readonly string[] HONORIFICS = new[]
        {
                "Mr","Ms","Mrs","Miss","Mx","Dr","Prof","Judge","Hon","Sir","Madam","Lady"
            };

        // Derived structures (stay in sync automatically)
        private static readonly HashSet<string> _honorifics =
            new(HONORIFICS, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> _capStop;

        static RedactionPresetManager()
        {
            _capStop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
                    "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday",
                    "We", "The", "This", "That", "Contract", "Vendor", "Alternate", "Phone", "ID",
                    "Street", "St", "Avenue", "Ave", "Road", "Rd", "Boulevard", "Blvd", "Lane", "Ln", "Drive", "Dr", "Court", "Ct",
                    "Main", "Market", "Pine", "Pennsylvania",
                    "Washington", "Springfield",
                    "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DC", "DE", "FL", "GA", "HI", "IA", "ID", "IL", "IN", "KS", "KY", "LA", "MA",
                    "MD", "ME", "MI", "MN", "MO", "MS", "MT", "NC", "ND", "NE", "NH", "NJ", "NM", "NV", "NY", "OH", "OK", "OR", "PA", "RI",
                    "SC", "SD", "TN", "TX", "UT", "VA", "VT", "WA", "WI", "WV", "WY",
                    "North", "South", "East", "West"
                };

            // Remove honorifics from the capstop list to prevent false negatives.
            _capStop.ExceptWith(_honorifics);
        }

        public void EnableRedaction(bool on) => _redactionOn = on;

        public void EnableRule(string ruleId, bool enabled)
        {
            lock (_enabledRules)
            {
                if (enabled) _enabledRules.Add(ruleId);
                else _enabledRules.Remove(ruleId);
            }
        }

        public bool HasAnyRuleEnabled => _redactionOn && (_enabledRules.Count > 0 || !string.IsNullOrWhiteSpace(_litText));
        public bool HasAnyPresetRuleEnabled => _redactionOn && _enabledRules.Any(id => !id.Equals("pii.literal", StringComparison.OrdinalIgnoreCase));
        public void SetLiteral(string text, bool matchCase, bool wholeWord, bool isRegex)
        {
            _litText = string.IsNullOrWhiteSpace(text) ? null : text;
            _litMatchCase = matchCase;
            _litWholeWord = wholeWord;
            _litIsRegex = isRegex;
            lock (_enabledRules)
            {
                if (_litText != null)
                    _enabledRules.Add("pii.literal");
                else
                    _enabledRules.Remove("pii.literal");
            }
            lock (_resolvers)
            {
                _resolvers["pii.literal"] = (forward, m, w) =>
                {
                    if (string.IsNullOrEmpty(_litText))
                    {
                        return new[] { ("", false, (int?)null) };
                    }
                    string pattern = _litIsRegex ? _litText : Regex.Escape(_litText); // Conditional escape
                    if (_litWholeWord) { pattern = $@"(?<!\w){pattern}(?!\w)"; }
                    if (!_litMatchCase) { pattern = $@"(?i){pattern}"; }
                    return new[] { (pattern, true, 100), ("", false, (int?)null) }; // Default 100ms timeout
                };
            }
        }

        public string GetFriendlyName(string ruleId)
        {
            if (ruleId.Equals("pii.literal", StringComparison.OrdinalIgnoreCase))
            {
                return $"Literal: {_litText ?? "None"}";
            }
            if (ruleId.StartsWith(LiteralRulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var raw = ruleId.Substring(LiteralRulePrefix.Length);
                return $"“{raw}”";
            }
            return _friendly.TryGetValue(ruleId, out var name) ? name : ruleId;
        }

        // optional: tiny counters so you can sanity-check what's being skipped by which resolver
        private readonly Dictionary<string, int> _collisionCounts = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, int> GetCollisionCountsSnapshot()
            => new Dictionary<string, int>(_collisionCounts);

        public void ResetCollisionCounters() => _collisionCounts.Clear();

        public bool CheckCollision(string text, int start, int length, params string[] resolverIds)
        {
            if (string.IsNullOrEmpty(text) || length <= 0 || resolverIds == null || resolverIds.Length == 0)
            {
                Debug.WriteLine($"[CheckCollision] early-exit: text? {text?.Length ?? 0}, len={length}, ids={resolverIds?.Length ?? 0}");
                return false;
            }

            GetLineBounds(text, start, out int lineStart, out int lineLen);
            string slice = text.Substring(lineStart, lineLen);

            Debug.WriteLine($"[CheckCollision] span=[{start},{length}) line=[{lineStart},{lineLen}) ids=[{string.Join(", ", resolverIds)}]");

            foreach (var id in resolverIds)
            {
                if (!_resolvers.TryGetValue(id, out var resolver))
                {
                    Debug.WriteLine($"[CheckCollision] resolver '{id}' not found; skipping.");
                    continue;
                }

                foreach (var (pattern, isValid, timeoutMs) in resolver(/*forward:*/ true, /*matchCase:*/ false, /*wholeWord:*/ false))
                {
                    if (!isValid || string.IsNullOrEmpty(pattern))
                    {
                        Debug.WriteLine($"[CheckCollision:{id}] skip invalid/empty pattern.");
                        continue;
                    }

                    Regex rx;
                    try
                    {
                        rx = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(timeoutMs ?? 200));
                    }
                    catch (ArgumentException ex)
                    {
                        Debug.WriteLine($"[CheckCollision:{id}] compile error: {ex.Message} (patternLen={pattern.Length})");
                        continue;
                    }

                    try
                    {
                        int checkedCount = 0;
                        foreach (Match m in rx.Matches(slice))
                        {
                            if (!m.Success || m.Length == 0) continue;
                            checkedCount++;

                            int gIdx = lineStart + m.Index;
                            bool overlap = !(start + length <= gIdx || gIdx + m.Length <= start);

                            if (overlap)
                            {
                                Debug.WriteLine($"[CheckCollision:{id}] OVERLAP with [{gIdx},{m.Length}) vs candidate [{start},{length}) (lineStart={lineStart})");
                                _collisionCounts.TryGetValue(id, out var c);
                                _collisionCounts[id] = c + 1;
                                return true;
                            }
                        }
                        Debug.WriteLine($"[CheckCollision:{id}] no overlap (checked {checkedCount} matches).");
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        Debug.WriteLine($"[CheckCollision:{id}] timeout after {timeoutMs ?? 200}ms; continuing.");
                    }
                }
            }

            Debug.WriteLine("[CheckCollision] no collision.");
            return false;
        }

        private static string Peek(string text, int idx, int len, int pad = 12)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int s = Math.Max(0, idx - pad);
            int e = Math.Min(text.Length, idx + len + pad);
            var frag = text.Substring(s, e - s).Replace("\r", " ").Replace("\n", " ");
            return frag;
        }
        private static void GetLineBounds(string text, int index, out int lineStart, out int lineLen)
        {
            if (index < 0) index = 0;
            if (index > text.Length) index = text.Length;

            int ls = text.LastIndexOf('\n', Math.Max(0, Math.Min(index, Math.Max(0, text.Length - 1))));
            lineStart = (ls >= 0) ? (ls + 1) : 0;

            int le = text.IndexOf('\n', index);
            if (le < 0) le = text.Length;

            lineLen = Math.Max(0, le - lineStart);
        }

        public bool TryFindNextHit(
    string text,
    int from,
    SearchMode mode,
    int originalStart,
    bool matchCase,
    bool wholeWord,
    out int index,
    out int length,
    out string ruleId)
        {
            index = -1; length = 0; ruleId = string.Empty;

            Debug.WriteLine($"BG2:ENTER TryFindNextHit mode={mode} from={from} origin={originalStart} hasWrapped={_hasWrapped} litOnly={IsLiteralOnlyEnabled()} litLen={(_litText == null ? 0 : _litText.Length)} rulesEnabled={HasAnyRuleEnabled}");

            // Literal-only: delegate to the shared engine (it already tracks wrap state)
            if (IsLiteralOnlyEnabled() && !string.IsNullOrEmpty(_litText))
            {
                var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                Debug.WriteLine($"BG2:L0 literal call start={from} orig={originalStart} regex={_litIsRegex} wholeWord={wholeWord} matchCase={matchCase} lines={lines.Count()}");
                bool ok = _searcher.TryFindNextLiteralOrRegex_Linewise(
                    text: text,
                    lines: lines,
                    query: _litText,
                    isRegex: _litIsRegex,
                    wholeWord: wholeWord,
                    matchCase: matchCase,
                    mode: mode,
                    start: from,
                    originalStart: originalStart,
                    out index,
                    out length);
                Debug.WriteLine(ok
                    ? $"BG2:L1 literal HIT idx={index} len={length}"
                    : "BG2:L1 literal MISS");
                return ok;
            }

            // Multi-rule presets
            switch (mode)
            {
                case SearchMode.Down:
                    Debug.WriteLine($"BG2:DOWN delegate from={from}");
                    {
                        bool ok = TryFindNextHit_Linewise(text, from, forward: true,
                                                          matchCase, wholeWord,
                                                          out index, out length, out ruleId);
                        Debug.WriteLine(ok
                            ? $"BG2:DOWN HIT idx={index} len={length} rid={ruleId}"
                            : "BG2:DOWN MISS");
                        return ok;
                    }

                case SearchMode.Up:
                    Debug.WriteLine($"BG2:UP delegate from={from}");
                    {
                        bool ok = TryFindNextHit_Linewise(text, from, forward: false,
                                                          matchCase, wholeWord,
                                                          out index, out length, out ruleId);
                        Debug.WriteLine(ok
                            ? $"BG2:UP HIT idx={index} len={length} rid={ruleId}"
                            : "BG2:UP MISS");
                        return ok;
                    }

                case SearchMode.WholeDocument:
                    {
                        if (string.IsNullOrEmpty(text) || !HasAnyRuleEnabled)
                        {
                            Debug.WriteLine("BG2:WHOLE early-exit (empty text or no rules)");
                            return false;
                        }

                        Debug.WriteLine($"BG2:WHOLE enter hasWrapped={_hasWrapped} from={from} origin={originalStart} textLen={(text?.Length ?? 0)}");

                        // ... (your existing preface)

                        if (!_hasWrapped)
                        {
                            // Current line bounds
                            GetLineBounds(text, from, out int currStart, out int currLen);
                            int currEnd = currStart + currLen;
                            bool inCurr = (currStart <= from && from < currEnd);
                            Debug.WriteLine($"BG2:LEG1 line bounds curr=[{currStart},{currEnd}) from={from} inCurr={inCurr}");

                            // 1a) Tail of current line [max(from,currStart) .. currEnd) — only if 'from' is actually inside this line
                            if (inCurr && from < currEnd)
                            {
                                int tailFrom = Math.Max(from, currStart);
                                Debug.WriteLine($"BG2:LEG1 tail slice [{tailFrom},{currEnd})");
                                if (TryFindNextHitInLineSlice(text, currStart, currEnd, tailFrom,
                                         forward: true, matchCase, wholeWord,
                                                              out index, out length, out ruleId))
                                {
                                    Debug.WriteLine($"BG2:LEG1 tail HIT idx={index} len={length} rid={ruleId}");
                                    return true;
                                }
                                Debug.WriteLine("BG2:LEG1 tail MISS");
                            }
                            else
                            {
                                Debug.WriteLine("BG2:LEG1 tail SKIP (from not inside curr line)");
                            }

                            // 1b) Subsequent lines
                            bool afterCurrent = false;
                            int i = 0;
                            foreach (var (s, e) in EnumerateLines(text))
                            {
                                i++;
                                bool containsFrom = (s <= from && from < e);
                                Debug.WriteLine($"BG2:LEG1 loop i={i} line=[{s},{e}) afterCurrent={afterCurrent} containsFrom={containsFrom}");

                                if (!afterCurrent)
                                {
                                    if (containsFrom)
                                    {
                                        // We already scanned the tail of the current line (if any); start with the next line.
                                        afterCurrent = true;
                                        Debug.WriteLine($"BG2:LEG1 flip afterCurrent=TRUE by contains(from) at i={i} → continue to next line");
                                        continue;
                                    }
                                    if (s >= from)
                                    {
                                        // Boundary case (from between lines): start scanning at this first line whose start ≥ from.
                                        afterCurrent = true;
                                        Debug.WriteLine($"BG2:LEG1 flip afterCurrent=TRUE by s>=from at i={i} → scan this line");
                                        // fall through to scan (s,e) below
                                    }
                                    else
                                    {
                                        continue;
                                    }
                                }

                                Debug.WriteLine($"BG2:LEG1 next line slice [{s},{e})");
                                if (TryFindNextHitInLineSlice(text, s, e, s,
                                         forward: true, matchCase, wholeWord,
                                                              out index, out length, out ruleId))
                                {
                                    Debug.WriteLine($"BG2:LEG1 line HIT idx={index} len={length} rid={ruleId}");
                                    return true;
                                }
                            }

                            Debug.WriteLine($"BG2:LEG1 MISS (no hit below caret) — afterCurrent_final={afterCurrent} (never flipped? → will WRAP)");

                            // No hit → wrap once and remember we wrapped
                            _hasWrapped = true;
                            Debug.WriteLine("BG2:WRAP set hasWrapped=true; scanning [0..origin)");

                            // 2) Wrapped scan: [BOF .. originalStart)
                            foreach (var (s, eFull) in EnumerateLines(text))
                            {
                                if (s >= originalStart)
                                {
                                    Debug.WriteLine($"BG2:LEG2 break (lineStart {s} ≥ origin {originalStart})");
                                    break;
                                }

                                Debug.WriteLine($"BG2:LEG2 slice [{s},{eFull})");
                                if (TryFindNextHitInLineSlice(text, s, eFull, s,
                                                              forward: true, matchCase, wholeWord,
                                                              out var idx2, out var len2, out var rid2))
                                {
                                    if (idx2 < originalStart)
                                    {
                                        index = idx2; length = len2; ruleId = rid2;
                                        Debug.WriteLine($"BG2:LEG2 HIT idx={index} len={length} rid={ruleId}");
                                        return true;
                                    }
                                    else
                                    {
                                        Debug.WriteLine($"BG2:LEG2 skip candidate at/after origin idx={idx2} origin={originalStart}");
                                    }
                                }
                            }

                            Debug.WriteLine("BG2:WHOLE MISS after wrap");
                            return false;
                        }
                        else
                        {
                            // Already wrapped: restrict to [from .. originalStart)
                            Debug.WriteLine($"BG2:WHOLE already-wrapped scan [from={from} .. origin={originalStart})");

                            foreach (var (s, eFull) in EnumerateLines(text))
                            {
                                if (eFull <= from) continue; // entirely before 'from'

                                if (s >= originalStart)
                                {
                                    Debug.WriteLine($"BG2:AW break (lineStart {s} ≥ origin {originalStart})");
                                    break;
                                }

                                int sliceFrom = Math.Max(from, s);
                                Debug.WriteLine($"BG2:AW slice [{sliceFrom},{eFull}) line=[{s},{eFull})");
                                if (TryFindNextHitInLineSlice(text, s, eFull, sliceFrom,
                                                              forward: true, matchCase, wholeWord,
                                                              out var idx3, out var len3, out var rid3))
                                {
                                    if (idx3 < originalStart)
                                    {
                                        index = idx3; length = len3; ruleId = rid3;
                                        Debug.WriteLine($"BG2:AW HIT idx={index} len={length} rid={ruleId}");
                                        return true;
                                    }
                                    else
                                    {
                                        Debug.WriteLine($"BG2:AW skip candidate at/after origin idx={idx3} origin={originalStart}");
                                    }
                                }
                            }

                            Debug.WriteLine("BG2:WHOLE already-wrapped MISS");
                            return false;
                        }

                    }

                default:
                    Debug.WriteLine("BG2:UNKNOWN mode");
                    return false;
            }
        }


        // NEW: mode-aware overload (no ruleId) for convenience
        public bool TryFindNextHit(string text, int from, SearchMode mode, int originalStart,
            bool matchCase, bool wholeWord,
            out int index, out int length)
            => TryFindNextHit(text, from, mode, originalStart, matchCase, wholeWord,
                out index, out length, out _);

        // UPDATED: keep the old signature working by forwarding to the new API
        public bool TryFindNextHit(
            string text,
            int from,
            bool forward,
            bool wholeWord,
            bool matchCase,
            out int index,
            out int length)
        {
            var mode = forward ? SearchMode.Down : SearchMode.Up;
            // originalStart == from since there’s no wrap in this legacy path
            return TryFindNextHit(text, from, mode, from, matchCase, wholeWord, out index, out length, out _);
        }


        public List<(int index, int length, string ruleId)> FindAllHits(string text, bool matchCase, bool wholeWord, RichTextBox rtb, out string newText)
        {
            var LblResults = new List<(int index, int length, string ruleId)>();
            newText = text ?? string.Empty;
            if (!_redactionOn || string.IsNullOrEmpty(text) || !HasAnyRuleEnabled)
                return LblResults;

            // 1) Collect per-line hits (literal-only fast path uses shared helper)
            List<(int index, int length, string ruleId)> allHits;

            if (IsLiteralOnlyEnabled() && !string.IsNullOrEmpty(_litText))
            {
                var lines = TextSearchLinewise.EnumeratePhysicalLines(text);
                var matches = TextSearchLinewise.CollectAllLiteralOrRegex_Linewise(
                    text: text,
                    lines: lines,
                    query: _litText,
                    isRegex: _litIsRegex,
                    wholeWord: wholeWord,
                    matchCase: matchCase);

                allHits = new List<(int index, int length, string ruleId)>(matches.Count);
                foreach (var (i, len) in matches)
                    allHits.Add((i, len, "pii.literal"));
            }
            else
            {
                allHits = new List<(int index, int length, string ruleId)>();
                foreach (var (s, e) in EnumerateLines(text))       // [s, e) global indices
                {
                    var lineHits = FindAllHitsInLine(text, s, e, matchCase, wholeWord);
                    if (lineHits.Count > 0) allHits.AddRange(lineHits);
                }
            }

            if (allHits.Count == 0)
            {
                newText = text;
                return LblResults;
            }

            // 2) Rebuild document once, masking each hit span (block char via dummy RTB)
            allHits.Sort((a, b) => a.index.CompareTo(b.index));
            using var dmyRtb = rtb != null ? MainForm.CreateMeasureRtb(rtb) : null;

            var sb = new StringBuilder(text.Length);
            int cursor = 0;
            int offset = 0;

            foreach (var (i, len, rid) in allHits)
            {
                if (i < cursor) continue; // skip overlapped (shouldn’t occur across lines)
                sb.Append(text, cursor, i - cursor);

                string src = text.Substring(i, len);
                string masked = MainForm.MaskUsingDummy(dmyRtb, src, '\u2588');
                sb.Append(masked);

                // Results are reported in new-text coordinates (as before in full-doc path)
                LblResults.Add((i + offset, len, rid));
                offset += masked.Length - len;
                cursor = i + len;
            }
            sb.Append(text, cursor, text.Length - cursor);
            newText = sb.ToString();

            return LblResults;
        }
    }

    internal static class NamesLexicon
    {
        // Canonical lists
        public static readonly string[] Honorifics = { "Mr", "Mrs", "Ms", "Dr", "Prof", "Judge", "Hon", /* … */ };

        // UPPER stopwords for headings; exact matches only
        public static readonly HashSet<string> FirstStopUpper = new(new[]
        { "THE", "OF", "AND", "LAW", "OFFICE", "DEPT", "DEPARTMENT", "STATE", "COUNTY", "CITY", "IN", "RE" },
        StringComparer.Ordinal);

        // Salutation/prefix (lower canonical); NPP trims exactly one if present
        public static readonly HashSet<string> Salutation = new(new[] { "to", "dear", "attn", "re", "for" },
        StringComparer.OrdinalIgnoreCase);

        // Suffix tokens; used in regex build & NPP checks
        public static readonly string[] SuffixTokens = {
        "P.C", "PC", "P.L.L.C", "PLLC", "L.L.C", "LLC", "L.L.P", "LLP", "L.L.L.P", "LLLP",
        "L.P", "LP", "P.A", "PA", "Inc", "Corp", "Ltd", "Esq", "Jr", "Sr", "II", "III", "IV", "V", "VI",
        "M.D", "D.O", "D.D.S", "D.M.D", "D.V.M", "O.D", "J.D", "LLM", "L.L.M", "PhD", "Ph.D", "Psy.D", "Ed.D", "Sc.D", "Pharm.D",
        "MBA", "CPA", "C.P.A", "CFA", "CFP", "P.E"
    };

        public static readonly string[] StateAbbr = { "AL", "AK", "AS", "AZ", "AR", "CA", "CO", "CT", "DC", "DE", "FL", "GA", "GU", "HI", "IA", "ID", "IL", "IN", "KS", "KY", "LA", "MA", "MD", "ME", "MI", "MN", "MO", "MP", "MS", "MT", "NC", "ND", "NE", "NH", "NJ", "NM", "NV", "NY", "OH", "OK", "OR", "PA", "PR", "RI", "SC", "SD", "TN", "TX", "UM", "UT", "VA", "VI", "VT", "WA", "WI", "WV", "WY" };

        // Shared punctuation classes
        public const string APClass = @"['\u2019\u2018\u02BC\u2032\u00B4]";
        public const string HYClass = @"[-\u2010\u2011\u2012\u2013]";

        // Builders for regex fragments (resolver)
        public static string BuildSuffixRegex() => @"(?i:(?:" + string.Join("|", SuffixTokens.Select(EscapeDots)) + @"))";
        public static string BuildStateAbbrRegex() => @"(?i:(?:" + string.Join("|", StateAbbr) + @"))";

        // Tiny utility: normalize dot versions for regex (e.g., "P.C" => "P\.?C\.?")
        private static string EscapeDots(string s)
        {
            // allow optional dots/spaces between letters in tokens that contain dots
            // "P.C" => P\.?\s?C\.?
            if (s.IndexOf('.') >= 0)
            {
                var parts = s.Split('.');
                return string.Join(@"\.?\s?", parts.Select(Regex.Escape)) + @"\.?";
            }
            return Regex.Escape(s);
        }
    }
}
