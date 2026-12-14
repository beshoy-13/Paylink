using System.Globalization;

using PayLink.SharedKernel;

namespace PayLink.Reconciliation;

/// <summary>Parses settlement CSV files formatted as: reference, amount, status, date.</summary>
public static class SettlementCsvParser
{
    public static IReadOnlyList<SettlementRecord> Parse(string csvContent)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            throw new FormatException("Settlement file is empty.");
        }

        string[] lines = csvContent
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length == 0)
        {
            throw new FormatException("Settlement file contains no rows.");
        }

        int startIndex = IsHeader(lines[0]) ? 1 : 0;
        if (startIndex >= lines.Length)
        {
            throw new FormatException("Settlement file contains no data rows.");
        }

        List<SettlementRecord> records = [];
        HashSet<string> seenReferences = new(StringComparer.Ordinal);

        for (int i = startIndex; i < lines.Length; i++)
        {
            SettlementRecord record = ParseLine(lines[i], i + 1);
            if (!seenReferences.Add(record.Reference))
            {
                throw new FormatException($"Duplicate reference '{record.Reference}' at line {i + 1}.");
            }

            records.Add(record);
        }

        return records;
    }

    private static bool IsHeader(string line)
    {
        string[] parts = line.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 4
            && string.Equals(parts[0], "reference", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[1], "amount", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[2], "status", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[3], "date", StringComparison.OrdinalIgnoreCase);
    }

    private static SettlementRecord ParseLine(string line, int lineNumber)
    {
        string[] parts = line.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
        {
            throw new FormatException($"Line {lineNumber} must have 4 comma-separated fields.");
        }

        string reference = parts[0];
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new FormatException($"Line {lineNumber} is missing a payment reference.");
        }

        if (!decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount)
            || amount <= 0m
            || decimal.Round(amount, 2) != amount)
        {
            throw new FormatException($"Line {lineNumber} has an invalid amount '{parts[1]}'.");
        }

        string status = parts[2];
        if (string.IsNullOrWhiteSpace(status))
        {
            throw new FormatException($"Line {lineNumber} is missing a status.");
        }

        if (!DateOnly.TryParse(parts[3], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            throw new FormatException($"Line {lineNumber} has an invalid date '{parts[3]}'.");
        }

        return new SettlementRecord(reference, Money.Of(amount), status, date);
    }
}