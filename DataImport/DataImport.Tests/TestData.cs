using System.Text;

namespace DataImport.Tests;

public static class TestData
{
    public const string Header = "Customer ID,First Name,Last Name,National ID,Email,Phone,Birth Date,Created Date";

    /// <summary>Deterministic valid T.C. number from a seed (first 9 digits = 100000000 + seed).</summary>
    public static string NationalId(int seed)
    {
        var d = (100_000_000 + seed).ToString().Select(c => c - '0').ToList();
        var tenth = ((d[0] + d[2] + d[4] + d[6] + d[8]) * 7 - (d[1] + d[3] + d[5] + d[7])) % 10;
        d.Add((tenth + 10) % 10);
        d.Add(d.Sum() % 10);
        return string.Concat(d);
    }

    public static string Line(int seed, string? prefix = null) =>
        $"{prefix}C{seed},Ad{seed},Soyad{seed},{NationalId(seed)},user{seed}@example.com,0532{seed % 10_000_000:D7},1990-01-01,2024-01-01";

    public static string Csv(IEnumerable<string> lines) => new StringBuilder(Header).AppendLine().AppendJoin('\n', lines).ToString();
}
