// // Parser.cs : CustomizablePWGenerator
// // Copyright (C) 2025  Ethan Hann
//
// // This program is free software: you can redistribute it and/or modify
// // it under the terms of the GNU General Public License as published by
// // the Free Software Foundation, either version 3 of the License, or
// // (at your option) any later version.
//
// // This program is distributed in the hope that it will be useful,
// // but WITHOUT ANY WARRANTY; without even the implied warranty of
// // MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// // GNU General Public License for more details.
//
// // You should have received a copy of the GNU General Public License
// // along with this program.  If not, see <https://www.gnu.org/licenses/>.

#region

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

#endregion

namespace CustomizablePWGenerator.Models;

public partial class Parser
{
    public readonly string DefaultSpecials = "!@#$%^&*()_+-=`~[]{};:'\",<.>?";

    // Non-random tokens
    private static readonly Regex DateToken = new(@"\{date(?::([^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex NumberToken = new(@"number\{([^}]+)\}", RegexOptions.Compiled);
    private static readonly Regex SpecialPlain = new(@"\{special\}", RegexOptions.Compiled);
    private static readonly Regex SpecialCount = new(@"\{special:(\d+)\}", RegexOptions.Compiled);
    private static readonly Regex SpecialCustom = new(@"\{special\{([^}:]+):(\d+)\}\}", RegexOptions.Compiled);
    private static readonly Regex SlashS = new(@"/s\{([^}]+)\}", RegexOptions.Compiled);
    private static readonly Regex AltName = new(@"\{name\{([^}]+)\}(?::([^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex LegacyName = new(@"\{name=""([^""]+)"";?([^}]*)\}", RegexOptions.Compiled);

    private readonly HashSet<char> _usedSpecials = new();

    private static int ParseCount(string value)
    {
        if (!int.TryParse(value, out var count) || count is < 0 or > 4096)
            throw new FormatException("Use a character count from 0 to 4096.");
        return count;
    }

    private static void CheckSize(int length)
    {
        if (length > 4096)
            throw new FormatException("Shorten the template. Each expansion must fit within 4096 characters.");
    }

    public Parser(string template)
    {
        ParsedString = template;
        CheckSize(template.Length);
        Pw = BuildPassword(template);
    }

    public string ParsedString { get; }
    public string Pw { get; }

    private string BuildPassword(string template)
    {
        // First handle ALL random tokens (manual balanced parse so nested braces are supported)
        var withRandom = ReplaceRandomTemplates(template);
        CheckSize(withRandom.Length);

        var sb = new StringBuilder(withRandom);

        // DATE
        ReplaceAll(sb, DateToken, m => ResolveDate(m.Groups[1].Value));
        // NUMBER
        ReplaceAll(sb, NumberToken, m => ResolveNumber(m.Groups[1].Value));

        // SPECIALS
        ReplaceAll(sb, SpecialCustom, m =>
        {
            var list = ExpandSpecialList(m.Groups[1].Value);
            var count = ParseCount(m.Groups[2].Value);
            return TakeSpecials(list, count);
        });
        ReplaceAll(sb, SpecialCount, m => TakeSpecials(DefaultSpecials, ParseCount(m.Groups[1].Value)));
        ReplaceAll(sb, SpecialPlain, _ => TakeSpecials(DefaultSpecials, 1));
        ReplaceAll(sb, SlashS, m =>
        {
            var list = ExpandSpecialList(m.Groups[1].Value);
            return TakeSpecials(list, 2);
        });

        // NAMES
        ReplaceAll(sb, AltName, m => BuildInitials(m.Groups[1].Value, m.Groups[2].Value));
        ReplaceAll(sb, LegacyName, m => BuildInitials(m.Groups[1].Value, m.Groups[2].Value));

        return sb.ToString();
    }

    // -------- Random template replacement (supports nested braces) --------
    private string ReplaceRandomTemplates(string input)
    {
        var result = new StringBuilder();
        int i = 0;
        while (i < input.Length)
        {
            if (input[i] == '{' && input.AsSpan(i).StartsWith("{random"))
            {
                // Parse balanced braces
                int start = i;
                int depth = 0;
                bool started = false;
                int j = i;
                for (; j < input.Length; j++)
                {
                    if (input[j] == '{')
                    {
                        depth++;
                        if (!started) started = true;
                    }
                    else if (input[j] == '}')
                    {
                        depth--;
                        if (started && depth == 0)
                        {
                            j++; // include closing brace
                            break;
                        }
                    }
                }
                if (depth != 0)
                {
                    // malformed - copy literally
                    result.Append(input[i]);
                    i++;
                    continue;
                }

                var token = input.Substring(start, j - start); // full random token
                var generated = GenerateRandomConstrained(token);
                result.Append(generated);
                CheckSize(result.Length);
                i = j;
            }
            else
            {
                result.Append(input[i]);
                i++;
            }
        }
        return result.ToString();
    }

    private string GenerateRandomConstrained(string token)
    {
        // Token forms:
        // {random} / {random:len}
        // {random{upper:3}{lower:5}{digit:2}{special{!s@s$s%:2}}:20}
        if (!token.StartsWith("{random")) return token;

        // Remove outer braces
        var inner = token[1..^1]; // random...
        // Strip leading 'random'
        inner = inner["random".Length..];

        // Find top-level colon specifying length (colon at depth 0 after removing outer)
        int length = 16;
        int depth = 0;
        int lenColonIndex = -1;
        for (int k = 0; k < inner.Length; k++)
        {
            var c = inner[k];
            if (c == '{') depth++;
            else if (c == '}') depth--;
            else if (c == ':' && depth == 0)
            {
                lenColonIndex = k;
            }
        }

        string constraintsSegment = string.Empty;
        if (lenColonIndex >= 0)
        {
            var lenPart = inner[(lenColonIndex + 1)..].Trim();
            length = ParseCount(lenPart);
            constraintsSegment = inner[..lenColonIndex];
        }
        else
        {
            constraintsSegment = inner;
        }

        constraintsSegment = constraintsSegment.Trim();
        if (constraintsSegment.Length == 0)
        {
            // Simple random
            return GenerateRandomPassword(length);
        }

        // Parse constraint tokens (top-level only)
        var constraintTokens = ExtractTopLevelTokens(constraintsSegment);

        int minUpper = 0, minLower = 0, minDigits = 0, minSpecial = 0;
        bool allowUpper = false, allowLower = false, allowDigits = false, allowSpecial = false;
        var specialPool = new HashSet<char>(DefaultSpecials);

        var rxUpper = new Regex(@"^\{upper:(\d+)\}$", RegexOptions.IgnoreCase);
        var rxLower = new Regex(@"^\{lower:(\d+)\}$", RegexOptions.IgnoreCase);
        var rxDigit = new Regex(@"^\{(?:digit|number):(\d+)\}$", RegexOptions.IgnoreCase);
        var rxSpecCount = new Regex(@"^\{special:(\d+)\}$", RegexOptions.IgnoreCase);
        var rxSpecOne = new Regex(@"^\{special\}$", RegexOptions.IgnoreCase);
        var rxSpecList = new Regex(@"^\{special\{([^}:]+):(\d+)\}\}$", RegexOptions.IgnoreCase);

        foreach (var ct in constraintTokens)
        {
            if (rxUpper.IsMatch(ct))
            {
                minUpper += ParseCount(rxUpper.Match(ct).Groups[1].Value);
                allowUpper = true;
            }
            else if (rxLower.IsMatch(ct))
            {
                minLower += ParseCount(rxLower.Match(ct).Groups[1].Value);
                allowLower = true;
            }
            else if (rxDigit.IsMatch(ct))
            {
                minDigits += ParseCount(rxDigit.Match(ct).Groups[1].Value);
                allowDigits = true;
            }
            else if (rxSpecCount.IsMatch(ct))
            {
                minSpecial += ParseCount(rxSpecCount.Match(ct).Groups[1].Value);
                allowSpecial = true;
            }
            else if (rxSpecOne.IsMatch(ct))
            {
                minSpecial += 1;
                allowSpecial = true;
            }
            else if (rxSpecList.IsMatch(ct))
            {
                var m = rxSpecList.Match(ct);
                var list = ExpandSpecialList(m.Groups[1].Value);
                foreach (var ch in list) specialPool.Add(ch);
                minSpecial += ParseCount(m.Groups[2].Value);
                allowSpecial = true;
            }
            // Unknown tokens are ignored (could extend later).
        }

        var requiredTotal = minUpper + minLower + minDigits + minSpecial;
        if (requiredTotal > length)
            throw new FormatException($"Increase the random length to at least {requiredTotal}.");

        const string U = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string L = "abcdefghijklmnopqrstuvwxyz";
        const string D = "0123456789";

        var specialString = new string(specialPool.ToArray());

        var fillerPools = new List<string>();
        if (allowUpper) fillerPools.Add(U);
        if (allowLower) fillerPools.Add(L);
        if (allowDigits) fillerPools.Add(D);
        if (allowSpecial) fillerPools.Add(specialString);

        if (fillerPools.Count == 0)
            fillerPools.AddRange(new[] { U, L, D, specialString });

        var passwordChars = new List<char>(length);

        // Required allocations
        for (int r = 0; r < minUpper; r++) passwordChars.Add(U[RandomNumberGenerator.GetInt32(U.Length)]);
        for (int r = 0; r < minLower; r++) passwordChars.Add(L[RandomNumberGenerator.GetInt32(L.Length)]);
        for (int r = 0; r < minDigits; r++) passwordChars.Add(D[RandomNumberGenerator.GetInt32(D.Length)]);
        for (int r = 0; r < minSpecial; r++) passwordChars.Add(specialString[RandomNumberGenerator.GetInt32(specialString.Length)]);

        // Fill remainder
        var combinedFill = string.Concat(fillerPools);
        while (passwordChars.Count < length)
            passwordChars.Add(combinedFill[RandomNumberGenerator.GetInt32(combinedFill.Length)]);

        // Shuffle
        for (int s = passwordChars.Count - 1; s > 0; s--)
        {
            var j = RandomNumberGenerator.GetInt32(s + 1);
            (passwordChars[s], passwordChars[j]) = (passwordChars[j], passwordChars[s]);
        }

        return new string(passwordChars.ToArray());
    }

    private static List<string> ExtractTopLevelTokens(string segment)
    {
        var tokens = new List<string>();
        int i = 0;
        while (i < segment.Length)
        {
            if (segment[i] == '{')
            {
                int depth = 0;
                int start = i;
                int j = i;
                for (; j < segment.Length; j++)
                {
                    if (segment[j] == '{') depth++;
                    else if (segment[j] == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            j++;
                            break;
                        }
                    }
                }
                tokens.Add(segment.Substring(start, j - start));
                i = j;
            }
            else
            {
                // Skip unexpected chars (whitespace)
                i++;
            }
        }
        return tokens;
    }

    // ---------- Generic replace helper ----------
    private static void ReplaceAll(StringBuilder sb, Regex regex, Func<Match, string> replace)
    {
        var text = sb.ToString();
        var matches = regex.Matches(text);
        if (matches.Count == 0) return;

        var rebuilt = new StringBuilder(text.Length);
        var last = 0;
        foreach (Match m in matches)
        {
            rebuilt.Append(text, last, m.Index - last);
            rebuilt.Append(replace(m));
            CheckSize(rebuilt.Length);
            last = m.Index + m.Length;
        }
        rebuilt.Append(text, last, text.Length - last);
        CheckSize(rebuilt.Length);
        sb.Clear();
        sb.Append(rebuilt.ToString());
    }

    private static string ExpandSpecialList(string rawList)
    {
        var parts = rawList.Split('s', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts);
    }

    private string TakeSpecials(string source, int count)
    {
        if (count <= 0 || string.IsNullOrEmpty(source)) return string.Empty;

        var result = new List<char>(count);
        var available = source.Where(c => !_usedSpecials.Contains(c)).Distinct().ToList();

        while (result.Count < count && available.Count > 0)
        {
            var idx = RandomNumberGenerator.GetInt32(available.Count);
            var ch = available[idx];
            result.Add(ch);
            _usedSpecials.Add(ch);
            available.RemoveAt(idx);
        }

        while (result.Count < count)
        {
            var ch = source[RandomNumberGenerator.GetInt32(source.Length)];
            if (result.Count == 0 || result[^1] != ch || source.Distinct().Count() == 1)
            {
                result.Add(ch);
                _usedSpecials.Add(ch);
            }
        }

        return new string(result.ToArray());
    }

    private static string ResolveDate(string formatArg)
    {
        if (string.IsNullOrWhiteSpace(formatArg))
            return DateTime.Now.ToString("yyyy", CultureInfo.InvariantCulture);

        var fmt = formatArg.Trim();
        fmt = Regex.Replace(fmt, "mm", "MM", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, "yyyy", "yyyy", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, @"\byy\b", "yy", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, "dd", "dd", RegexOptions.IgnoreCase);

        try { return DateTime.Now.ToString(fmt, CultureInfo.InvariantCulture); }
        catch { return DateTime.Now.ToString("yyyy", CultureInfo.InvariantCulture); }
    }

    private static string ResolveNumber(string inner)
    {
        inner = inner.Trim();
        if (inner.StartsWith("date", StringComparison.OrdinalIgnoreCase))
        {
            var format = inner.Contains(':') ? inner[(inner.IndexOf(':') + 1)..] : string.Empty;
            return ResolveDate(format);
        }

        if (inner.Contains(':'))
        {
            var parts = inner.Split(':', 2);
            var count = ParseCount(parts[0]);
            var range = parts[1].Split('-');
            if (range.Length != 2 || !int.TryParse(range[0], out var start) ||
                !int.TryParse(range[1], out var end) || start > end || end == int.MaxValue)
                throw new FormatException("Use a number range with the smaller value first, like number{4:0-9}.");
            return GenerateDigits(count, start, end);
        }

        return GenerateDigits(ParseCount(inner), 0, 9);
    }

    private static string GenerateDigits(int count, int start, int end)
    {
        if (count <= 0) return string.Empty;
        var sb = new StringBuilder(count);
        for (int i = 0; i < count; i++)
            sb.Append(RandomNumberGenerator.GetInt32(start, end + 1));
        return sb.ToString();
    }

    private static string GenerateRandomPassword(int length)
    {
        if (length <= 0) return string.Empty;

        const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string lower = "abcdefghijklmnopqrstuvwxyz";
        const string digits = "0123456789";
        const string specials = "!@#$%^&*()_+-=`~[]{};:'\",<.>?";
        var all = upper + lower + digits + specials;

        var chars = new List<char>(length);
        if (length >= 4)
        {
            chars.Add(upper[RandomNumberGenerator.GetInt32(upper.Length)]);
            chars.Add(lower[RandomNumberGenerator.GetInt32(lower.Length)]);
            chars.Add(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
            chars.Add(specials[RandomNumberGenerator.GetInt32(specials.Length)]);
        }
        while (chars.Count < length)
            chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);

        for (int i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    private static string BuildInitials(string displayName, string modifiers)
    {
        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return string.Empty;

        var first = parts[0][0];
        var second = parts.Length > 1 ? parts[^1][0] : '\0';

        var mods = (modifiers ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(m => m.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (mods.Contains("upperFirst")) first = char.ToUpper(first);
        if (mods.Contains("lowerFirst")) first = char.ToLower(first);
        if (second != '\0')
        {
            if (mods.Contains("upperSecond")) second = char.ToUpper(second);
            if (mods.Contains("lowerSecond")) second = char.ToLower(second);
        }

        return second == '\0' ? $"{first}" : $"{first}{second}";
    }
}
