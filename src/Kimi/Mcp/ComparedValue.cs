// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using static System.FormattableString;

namespace Kimi.Mcp;

/// <summary>Writes a value that a verification compared as Kimigayo writes it, so that it can stand in a test.</summary>
internal static class ComparedValue
{
    /// <summary>Writes a value.</summary>
    /// <param name="kind">Its kind, as the record of a failure has it (<see cref="Testing.TestFailure.Values"/>): 1 bool, 2 signed, 3 unsigned, 4 floating, 5 char.</param>
    /// <param name="width">Its width in bits.</param>
    /// <param name="bits">Its bits, hexadecimal.</param>
    /// <returns>The text.</returns>
    public static string Of(int kind, int width, string bits)
    {
        var value = UInt128.Parse(bits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return kind switch
        {
            1 => value == 0 ? "false" : "true",
            2 => ((Int128)(value << (128 - width)) >> (128 - width)).ToString(CultureInfo.InvariantCulture),
            3 => value.ToString(CultureInfo.InvariantCulture),
            4 => Float(width == 32 ? BitConverter.UInt32BitsToSingle((uint)value).ToString(CultureInfo.InvariantCulture) : BitConverter.UInt64BitsToDouble((ulong)value).ToString(CultureInfo.InvariantCulture)),
            _ => Char(new((uint)value)),
        };
    }

    // .NET gives the fewest digits that are read as the same value, as SPEC 22.10.2 asks; their layout is the language's, with the ".0" by which a literal is a floating one.
    private static string Float(string shortest)
    {
        if (!char.IsAsciiDigit(shortest[^1]))
        {
            return shortest; // NaN and the infinities.
        }

        var (sign, parts) = (shortest[0] == '-' ? "-" : string.Empty, shortest.TrimStart('-').Split('E'));
        var written = parts[0].Replace(".", string.Empty, StringComparison.Ordinal);
        var digits = written.TrimStart('0');
        var point = parts[0].IndexOf('.', StringComparison.Ordinal) is >= 0 and var at ? at : written.Length;
        var exponent = point - 1 - (written.Length - digits.Length) + (parts.Length == 1 ? 0 : int.Parse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        digits = digits.TrimEnd('0');
        return sign + exponent switch
        {
            _ when digits.Length == 0 => "0.0",
            < -4 or >= 16 => Invariant($"{digits[0]}{(digits.Length == 1 ? string.Empty : ".")}{digits[1..]}e{exponent}"),
            < 0 => $"0.{new string('0', -exponent - 1)}{digits}",
            _ when digits.Length <= exponent + 1 => digits.PadRight(exponent + 1, '0') + ".0",
            _ => digits.Insert(exponent + 1, "."),
        };
    }

    // Escaped where SPEC 2.8 asks for it, and where the scalar value would not be seen or not stand alone.
    private static string Char(Rune value) => value.Value switch
    {
        0 => "'\\0'",
        '\t' => "'\\t'",
        '\n' => "'\\n'",
        '\r' => "'\\r'",
        0x1B => "'\\e'",
        '\'' => "'\\''",
        '\\' => "'\\\\'",
        ' ' => "' '",
        _ when Rune.GetUnicodeCategory(value) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator or
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned => $"'\\u({value.Value:x})'",
        _ => $"'{value}'",
    };
}
