using System.Globalization;
using System.Text.RegularExpressions;

namespace DataImport.Processing;

public sealed record CustomerRow(
    string CustomerId, string FirstName, string LastName, string NationalId,
    string Email, string? Phone, DateOnly BirthDate, DateTime CreatedDate);

public static class CustomerValidator
{
    public static readonly string[] Headers =
        ["Customer ID", "First Name", "Last Name", "National ID", "Email", "Phone", "Birth Date", "Created Date"];

    static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy"];
    static readonly string[] DateTimeFormats =
        ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "dd.MM.yyyy", "dd.MM.yyyy HH:mm:ss"];

    static readonly Regex CustomerIdRegex = new(@"^[A-Za-z0-9_-]{1,50}$", RegexOptions.Compiled);
    static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$", RegexOptions.Compiled);
    static readonly Regex PhoneRegex = new(@"^(\+90|0)?[2-5]\d{9}$", RegexOptions.Compiled);
    static readonly Regex PhoneNoise = new(@"[\s\-()]", RegexOptions.Compiled);

    /// <summary>
    /// Checks that the CSV header has exactly the expected columns in the expected order.
    /// Comparison ignores case, surrounding spaces and the UTF-8 BOM that Excel adds.
    /// </summary>
    /// <param name="header">The first record of the file, or <c>null</c> if the file is empty.</param>
    /// <returns><c>null</c> when the header is valid; otherwise an error message listing the expected columns.</returns>
    public static string? ValidateHeader(string[]? header)
    {
        var actual = header?.Select(h => h.Trim().TrimStart('\uFEFF')).ToArray() ?? [];
        return actual.SequenceEqual(Headers, StringComparer.OrdinalIgnoreCase)
            ? null
            : $"Invalid CSV header. Expected: {string.Join(", ", Headers)}";
    }

    /// <summary>
    /// Validates a single CSV record against the customer business rules.
    /// All problems in the row are collected, not just the first one.
    /// </summary>
    /// <param name="fields">The raw column values of one CSV record, in header order.</param>
    /// <param name="today">Reference date for "cannot be in the future" checks; passed in so tests are deterministic.</param>
    /// <param name="row">The parsed and normalized customer when the record is valid; otherwise <c>null</c>.</param>
    /// <returns><c>null</c> when the record is valid; otherwise all error messages joined with "; ".</returns>
    public static string? Validate(string[] fields, DateOnly today, out CustomerRow? row)
    {
        row = null;
        if (fields.Length != Headers.Length)
            return $"Expected {Headers.Length} columns but found {fields.Length}";

        var f = fields.Select(x => x.Trim()).ToArray();
        var errors = new List<string>();

        for (var i = 0; i < f.Length; i++)
            if (i != 5 && f[i].Length == 0) errors.Add($"{Headers[i]} is required"); // 5 = Phone, isteğe bağlı

        if (f[0].Length > 0 && !CustomerIdRegex.IsMatch(f[0]))
            errors.Add("Customer ID must be 1-50 characters of letters, digits, '-' or '_'");
        if (f[1].Length > 100) errors.Add("First Name must be at most 100 characters");
        if (f[2].Length > 100) errors.Add("Last Name must be at most 100 characters");
        if (f[3].Length > 0 && !IsValidNationalId(f[3]))
            errors.Add("National ID is not a valid T.C. identity number");
        if (f[4].Length > 0 && (f[4].Length > 254 || !EmailRegex.IsMatch(f[4])))
            errors.Add("Email format is invalid");

        var phone = PhoneNoise.Replace(f[5], "");
        if (phone.Length > 0 && !PhoneRegex.IsMatch(phone))
            errors.Add("Phone format is invalid (expected Turkish number, e.g. 05321234567)");

        DateOnly birth = default;
        if (f[6].Length > 0)
        {
            if (!DateOnly.TryParseExact(f[6], DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out birth))
                errors.Add("Birth Date must be a valid date (yyyy-MM-dd or dd.MM.yyyy)");
            else if (birth > today) errors.Add("Birth Date cannot be in the future");
            else if (birth < today.AddYears(-120)) errors.Add("Birth Date is older than 120 years");
        }

        DateTime created = default;
        if (f[7].Length > 0)
        {
            if (!DateTime.TryParseExact(f[7], DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out created))
                errors.Add("Created Date must be a valid date (yyyy-MM-dd [HH:mm:ss])");
            else if (DateOnly.FromDateTime(created) > today) errors.Add("Created Date cannot be in the future");
            else if (birth != default && DateOnly.FromDateTime(created) < birth) errors.Add("Created Date cannot be before Birth Date");
        }

        if (errors.Count > 0) return string.Join("; ", errors);

        row = new CustomerRow(f[0], f[1], f[2], f[3], f[4].ToLowerInvariant(), phone.Length > 0 ? phone : null, birth, created);
        return null;
    }

    /// <summary>
    /// Checks whether a string is a valid Turkish national ID (T.C. kimlik no).
    /// Rules: exactly 11 digits, the first digit is not zero, the 10th digit equals
    /// ((sum of digits 1,3,5,7,9) * 7 - (sum of digits 2,4,6,8)) mod 10,
    /// and the 11th digit equals (sum of the first 10 digits) mod 10.
    /// </summary>
    /// <param name="s">The national ID to check, without spaces.</param>
    /// <returns><c>true</c> when the format and both checksum digits are correct; otherwise <c>false</c>.</returns>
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