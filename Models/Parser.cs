// // Parser.cs : CustomizablePWGenerator
// // Copyright (C) 2025  Ethan Hann
// //
// // This program is free software: you can redistribute it and/or modify
// // it under the terms of the GNU General Public License as published by
// // the Free Software Foundation, either version 3 of the License, or
// // (at your option) any later version.
// //
// // This program is distributed in the hope that it will be useful,
// // but WITHOUT ANY WARRANTY; without even the implied warranty of
// // MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// // GNU General Public License for more details.
// //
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

    // Tokens
    private static readonly Regex RandomToken = new(@"\{random(?::(\d+))?\}", RegexOptions.Compiled);                    // {random} | {random:24}
    private static readonly Regex DateToken = new(@"\{date(?::([^}]+))?\}", RegexOptions.Compiled);                    // {date} | {date:mmddyyyy}
    private static readonly Regex NumberToken = new(@"number\{([^}]+)\}", RegexOptions.Compiled);                        // number{...}
    private static readonly Regex SpecialPlain = new(@"\{special\}", RegexOptions.Compiled);                              // {special}
    private static readonly Regex SpecialCount = new(@"\{special:(\d+)\}", RegexOptions.Compiled);                        // {special:2}
    private static readonly Regex SpecialCustom = new(@"\{special\{([^}:]+):(\d+)\}\}", RegexOptions.Compiled);           // {special{!s@s$s%:3}}
    private static readonly Regex SlashS = new(@"/s\{([^}]+)\}", RegexOptions.Compiled);                            // /s{$s@s!}
    private static readonly Regex AltName = new(@"\{name\{([^}]+)\}(?::([^}]+))?\}", RegexOptions.Compiled);        // {name{John Smith}:upperFirst,lowerSecond}
    private static readonly Regex LegacyName = new(@"\{name=""([^""]+)"";?([^}]*)\}", RegexOptions.Compiled);          // {name="John Smith";upperFirst,lowerSecond}

    // Track used specials in a single generation to reduce duplicates across tokens
    private readonly HashSet<char> _usedSpecials = new();

    public Parser(string template)
    {
        ParsedString = template;
        Pw = BuildPassword(template);
    }

    public string ParsedString { get; }
    public string Pw { get; }

    private string BuildPassword(string template)
    {
        var sb = new StringBuilder(template);

        // Order matters minimally; use independent passes
        ReplaceAll(sb, RandomToken, m =>
        {
            var len = string.IsNullOrWhiteSpace(m.Groups[1].Value) ? 16 : int.Parse(m.Groups[1].Value);
            return GenerateRandomPassword(len);
        });

        // {date[:format]} where format supports mm, dd, yy, yyyy and separators (-_/.) mapped to .NET patterns
        ReplaceAll(sb, DateToken, m => ResolveDate(m.Groups[1].Value));

        // number{...}
        ReplaceAll(sb, NumberToken, m => ResolveNumber(m.Groups[1].Value));

        // Specials
        ReplaceAll(sb, SpecialCustom, m =>
        {
            var list = ExpandSpecialList(m.Groups[1].Value);
            var count = int.Parse(m.Groups[2].Value);
            return TakeSpecials(list, count);
        });

        ReplaceAll(sb, SpecialCount, m =>
        {
            var count = int.Parse(m.Groups[1].Value);
            return TakeSpecials(DefaultSpecials, count);
        });

        // NOTE: default {special} -> ONE character
        ReplaceAll(sb, SpecialPlain, _ => TakeSpecials(DefaultSpecials, 1));

        // Names
        ReplaceAll(sb, AltName, m => BuildInitials(m.Groups[1].Value, m.Groups[2].Value));
        ReplaceAll(sb, LegacyName, m => BuildInitials(m.Groups[1].Value, m.Groups[2].Value));

        return sb.ToString();
    }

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
            last = m.Index + m.Length;
        }
        rebuilt.Append(text, last, text.Length - last);

        sb.Clear();
        sb.Append(rebuilt.ToString());
    }

    private static string ExpandSpecialList(string rawList)
    {
        // Example: "!s@s$s%" -> "!@$%"
        var parts = rawList.Split('s', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts);
    }

    private string TakeSpecials(string source, int count)
    {
        if (count <= 0 || string.IsNullOrEmpty(source)) return string.Empty;

        var result = new List<char>(count);

        // Prefer characters not yet used in this password
        var available = source.Where(c => !_usedSpecials.Contains(c)).Distinct().ToList();

        // Take as many unique as possible
        while (result.Count < count && available.Count > 0)
        {
            var idx = RandomNumberGenerator.GetInt32(available.Count);
            var ch = available[idx];
            result.Add(ch);
            _usedSpecials.Add(ch);
            available.RemoveAt(idx);
        }

        // If we still need more, allow repeats but avoid immediate duplicates in the produced segment
        while (result.Count < count)
        {
            var ch = source[RandomNumberGenerator.GetInt32(source.Length)];
            if (result.Count == 0 || result[^1] != ch || source.Distinct().Count() == 1)
            {
                result.Add(ch);
                _usedSpecials.Add(ch); // track globally anyway
            }
        }

        return new string(result.ToArray());
    }

    private static string ResolveDate(string formatArg)
    {
        // Default: {date} -> current year
        if (string.IsNullOrWhiteSpace(formatArg))
            return DateTime.Now.ToString("yyyy", CultureInfo.InvariantCulture);

        // Accept user-friendly tokens: mm, dd, yy, yyyy and separators - _ / .
        // Map "mm" (user meaning month) -> "MM" (.NET month)
        // Keep dd, yy, yyyy as-is (already valid)
        var fmt = formatArg.Trim();

        // Normalize common variants (case-insensitive)
        fmt = Regex.Replace(fmt, "mm", "MM", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, "yyyy", "yyyy", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, @"\byy\b", "yy", RegexOptions.IgnoreCase);
        fmt = Regex.Replace(fmt, "dd", "dd", RegexOptions.IgnoreCase);

        // Allow separators: '-', '_', '/', '.'
        // Everything else is passed through; if invalid, .NET may throw. Guard with try/catch and fallback.
        try
        {
            return DateTime.Now.ToString(fmt, CultureInfo.InvariantCulture);
        }
        catch
        {
            return DateTime.Now.ToString("yyyy", CultureInfo.InvariantCulture);
        }
    }

    private static string ResolveNumber(string inner)
    {
        inner = inner.Trim();

        // number{date} or number{date:...}
        if (inner.StartsWith("date", StringComparison.OrdinalIgnoreCase))
        {
            var format = inner.Contains(':')
                ? inner[(inner.IndexOf(':') + 1)..]
                : string.Empty;

            return ResolveDate(format);
        }

        // number{count:start-end}
        if (inner.Contains(':'))
        {
            var parts = inner.Split(':', StringSplitOptions.RemoveEmptyEntries);
            var count = int.Parse(parts[0]);
            var range = parts[1].Split('-', StringSplitOptions.RemoveEmptyEntries);
            var start = int.Parse(range[0]);
            var end = int.Parse(range[1]);
            return GenerateDigits(count, start, end);
        }

        // number{count}
        return GenerateDigits(int.Parse(inner), 0, 9);
    }

    private static string GenerateDigits(int count, int start, int end)
    {
        if (count <= 0) return string.Empty;
        var sb = new StringBuilder(count);
        for (var i = 0; i < count; i++)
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

        // Shuffle
        for (var i = chars.Count - 1; i > 0; i--)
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