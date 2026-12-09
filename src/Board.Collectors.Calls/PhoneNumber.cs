namespace Board.Collectors.Calls;

/// <summary>
/// Phone number normalisation to E.164 (<c>+</c> and 8-15 digits) so the same number written differently hashes the
/// same. National numbers get the configured default country code (D131). Returns null for numbers that cannot be a
/// callable E.164 number: private/withheld markers (<c>-1</c>, <c>-2</c>, empty), short codes, letters.
/// </summary>
public static class PhoneNumber
{
    public static string? Normalize(string? raw, string defaultCountryCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultCountryCode);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Any(char.IsAsciiLetter))
        {
            return null;
        }

        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());
        string candidate;
        if (trimmed.StartsWith('+'))
        {
            candidate = digits;
        }
        else if (digits.StartsWith("00", StringComparison.Ordinal))
        {
            candidate = digits[2..];
        }
        else if (defaultCountryCode == "1" && digits.StartsWith("011", StringComparison.Ordinal))
        {
            candidate = digits[3..];
        }
        else if (defaultCountryCode == "1")
        {
            // NANP: 10-digit national numbers, or 11 digits with the leading 1.
            candidate = digits.Length switch
            {
                10 => "1" + digits,
                11 when digits[0] == '1' => digits,
                _ => string.Empty,
            };
        }
        else
        {
            var national = digits.StartsWith('0') ? digits[1..] : digits;
            candidate = national.Length >= 6 ? defaultCountryCode + national : string.Empty;
        }

        return candidate.Length is >= 8 and <= 15 && candidate[0] != '0' ? "+" + candidate : null;
    }

    /// <summary>The D9 display hint: the last four digits of a normalised number.</summary>
    public static string Last4(string normalized)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalized);
        return normalized[^4..];
    }
}
