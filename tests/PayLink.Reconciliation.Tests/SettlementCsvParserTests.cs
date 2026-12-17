using PayLink.SharedKernel;

namespace PayLink.Reconciliation.Tests;

public class SettlementCsvParserTests
{
    [Fact]
    public void Parse_WithHeader_ReturnsAllRecords()
    {
        const string csv =
            "reference,amount,status,date\n" +
            "R1,350.00,Completed,2026-12-14\n" +
            "R2,100.50,Settled,2026-12-14\n";

        var records = SettlementCsvParser.Parse(csv);

        Assert.Equal(2, records.Count);
        Assert.Equal(new SettlementRecord("R1", Money.Of(350.00m), "Completed", new DateOnly(2026, 12, 14)), records[0]);
        Assert.Equal(new SettlementRecord("R2", Money.Of(100.50m), "Settled", new DateOnly(2026, 12, 14)), records[1]);
    }

    [Fact]
    public void Parse_WithoutHeader_ReturnsRecords()
    {
        const string csv = "R1,350.00,Completed,2026-12-14";

        var records = SettlementCsvParser.Parse(csv);

        var record = Assert.Single(records);
        Assert.Equal("R1", record.Reference);
        Assert.Equal(Money.Of(350.00m), record.Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("reference,amount,status,date\n")]
    [InlineData("R1,350.00,Completed")]
    [InlineData("R1,not-a-number,Completed,2026-12-14")]
    [InlineData("R1,0.00,Completed,2026-12-14")]
    [InlineData("R1,-10.00,Completed,2026-12-14")]
    [InlineData("R1,10.123,Completed,2026-12-14")]
    [InlineData(",350.00,Completed,2026-12-14")]
    [InlineData("R1,350.00,,2026-12-14")]
    [InlineData("R1,350.00,Completed,not-a-date")]
    public void Parse_InvalidCsv_ThrowsFormatException(string csv)
    {
        Assert.Throws<FormatException>(() => SettlementCsvParser.Parse(csv));
    }

    [Fact]
    public void Parse_DuplicateReferenceInFile_ThrowsFormatException()
    {
        const string csv =
            "reference,amount,status,date\n" +
            "R1,350.00,Completed,2026-12-14\n" +
            "R1,350.00,Completed,2026-12-14";

        Assert.Throws<FormatException>(() => SettlementCsvParser.Parse(csv));
    }
}