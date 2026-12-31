// Soil Linux adaptation, 2026-10-12. Preserve upstream GPL-3.0 licensing.
using System;
using System.Text.RegularExpressions;

namespace XIVLauncher.Common.Util;

/// <summary>Redacts known authentication fields before native game output reaches a terminal or log.</summary>
public static class SensitiveGameOutput
{
    private static readonly Regex AuthenticationAssignment = new(
        @"\b(?:DEV\.TestSID|XL\.SndaId|TestSID|SessionId|SndaId|AutoLoginSessionKey|ticket|codeKey|password|Tgt|CASTGC|CASCID|access_token|refresh_token|authorization|cookie|set-cookie|token|pushMsgSessionKey|loginAccount|account|passwd|client_secret|authCode|accessToken|github_token|macId|userName|dynamicKey|loginName|sndaID|userId)\b[""']?\s*[:=]|(?:--?(?:password|token|ticket|access_token)\s+|\bBearer\s+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    public static string Redact(string line)
    {
        if (string.IsNullOrEmpty(line)) return line;
        try
        {
            // Omit the complete line: native helpers may print several arguments together.
            return AuthenticationAssignment.IsMatch(line)
                ? "[authentication parameters omitted]"
                : line;
        }
        catch (RegexMatchTimeoutException)
        {
            return "[native output omitted: redaction limit]";
        }
    }
}
