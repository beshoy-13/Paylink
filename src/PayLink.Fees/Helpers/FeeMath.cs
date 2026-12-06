namespace PayLink.Fees;

// The single place that decides how money is rounded (decision 24).
internal static class FeeMath
{
    public static decimal Round(decimal value)
    {
        return Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    public static bool HasAtMostTwoDecimals(decimal value)
    {
        return value == Round(value);
    }

    // Configured money values are rejected, never silently rounded: a wrong configuration should fail loudly.
    public static void ThrowIfNotMoney(decimal value, string parameterName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, parameterName);

        if (!HasAtMostTwoDecimals(value))
        {
            throw new ArgumentException("A money value must have at most 2 decimal places.", parameterName);
        }
    }
}