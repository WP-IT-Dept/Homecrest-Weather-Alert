namespace HomecrestWeatherAlert.Services;

public static class SmsOptInKeywords
{
    /// <summary>
    /// Common US SMS opt-in / resume keywords (Twilio START / UNSTOP / YES).
    /// Matched as the whole message body (trimmed), case-insensitive.
    /// </summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "START",
        "UNSTOP",
        "YES"
    };

    public static bool IsOptIn(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        var trimmed = body.Trim();
        trimmed = trimmed.TrimEnd('.', '!', '?');
        return Keywords.Contains(trimmed);
    }
}
