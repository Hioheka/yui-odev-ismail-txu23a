namespace DataImport.Processing;

public static class CustomerValidator
{
    public static bool IsValidNationalId(string s)
    {
        if (s.Length != 11 || s[0] == '0') return false;

        var d = new int[11];
        for (var i = 0; i < 11; i++)
        {
            if (!char.IsAsciiDigit(s[i])) return false;
            d[i] = s[i] - '0';
        }

        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = ((odd * 7 - even) % 10 + 10) % 10;

        var sum = 0;
        for (var i = 0; i < 10; i++) sum += d[i];

        return d[9] == tenth && sum % 10 == d[10];
    }
}