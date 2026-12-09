using System.Globalization;

namespace Husnexa.Core;

/// <summary>Reads times typed by the user: "90", "1:30", "0:01:30" or "1:30.5".</summary>
public static class TimeInput
{
    /// <returns>Seconds; null for an empty box. <paramref name="valid"/> is false for nonsense.</returns>
    public static double? Parse(string? text, out bool valid)
    {
        valid = true;
        text = text?.Trim() ?? "";
        if (text.Length == 0) return null;

        var parts = text.Split(':');
        if (parts.Length > 3) { valid = false; return null; }

        double total = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0)
            {
                valid = false;
                return null;
            }
            total = total * 60 + n;
        }
        return total;
    }
}
