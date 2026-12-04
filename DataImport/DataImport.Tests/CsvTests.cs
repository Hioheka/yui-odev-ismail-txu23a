using System.Text;
using DataImport.Processing;

namespace DataImport.Tests;

public class CsvTests
{
    static List<(int Row, string[] Fields)> ReadAll(byte[] bytes)
    {
        using var parser = Csv.OpenParser(new MemoryStream(bytes));
        var rows = new List<(int, string[])>();
        while (parser.Read()) rows.Add((parser.Row, parser.Record!));
        return rows;
    }

    static List<(int Row, string[] Fields)> ReadAll(string content) => ReadAll(Encoding.UTF8.GetBytes(content));

    [Fact]
    public void Reads_comma_separated_records_with_row_numbers()
    {
        var rows = ReadAll("a,b,c\n1,2,3\n");
        Assert.Equal(["1", "2", "3"], rows[1].Fields);
        Assert.Equal(2, rows[1].Row); // header is row 1
    }

    [Fact]
    public void Detects_semicolon_delimiter()
    {
        var rows = ReadAll("a;b;c\n1;2;3\n");
        Assert.Equal(["1", "2", "3"], rows[1].Fields);
    }

    [Fact]
    public void Handles_quoted_commas_quotes_and_newlines()
    {
        var rows = ReadAll("a,b\n\"Ali, Veli\",\"x\"\"y\"\n\"line1\nline2\",z\n");
        Assert.Equal("Ali, Veli", rows[1].Fields[0]);
        Assert.Equal("x\"y", rows[1].Fields[1]);
        Assert.Equal("line1\nline2", rows[2].Fields[0]);
    }

    [Fact]
    public void Strips_utf8_bom_from_header()
    {
        const string header = "Customer ID,First Name,Last Name,National ID,Email,Phone,Birth Date,Created Date\n";
        var rows = ReadAll([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(header)]);
        Assert.Equal("Customer ID", rows[0].Fields[0]);
        Assert.Null(CustomerValidator.ValidateHeader(rows[0].Fields));
    }
}