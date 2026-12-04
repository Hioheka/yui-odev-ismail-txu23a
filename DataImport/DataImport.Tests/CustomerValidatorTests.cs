using DataImport.Processing;

namespace DataImport.Tests;

public class CustomerValidatorTests
{
    [Theory]
    [InlineData("10000000146", true)]
    [InlineData("12345678950", true)]
    [InlineData("12345678951", false)] // 11. hane yanlış
    [InlineData("12345678940", false)] // 10. hane yanlış
    [InlineData("02345678950", false)] // 0 ile başlıyor
    [InlineData("1234567895", false)]  // 10 hane
    [InlineData("123456789555", false)]  // 12 hane
    [InlineData("1234567895a", false)] // harf var
    public void National_id_checksum(string tc, bool expected) =>
        Assert.Equal(expected, CustomerValidator.IsValidNationalId(tc));
    static readonly DateOnly Today = new(2026, 12, 3);

    static string[] Row(string id = "C1", string first = "Ayşe", string last = "Yılmaz", string tc = "10000000146",
        string email = "ayse@example.com", string phone = "0532 123 45 67", string birth = "1990-05-10", string created = "2024-01-15 10:30:00")
        => [id, first, last, tc, email, phone, birth, created];

    [Fact]
    public void Valid_row_is_parsed_and_normalized()
    {
        var error = CustomerValidator.Validate(Row(email: "Ayse@Example.COM"), Today, out var row);
        Assert.Null(error);
        Assert.NotNull(row);
        Assert.Equal("ayse@example.com", row.Email);
        Assert.Equal("05321234567", row.Phone);
        Assert.Equal(new DateOnly(1990, 5, 10), row.BirthDate);
    }

    [Fact]
    public void Phone_is_optional_and_turkish_date_format_is_accepted()
    {
        Assert.Null(CustomerValidator.Validate(Row(phone: "", birth: "10.05.1990", created: "15.01.2024"), Today, out var row));
        Assert.Null(row!.Phone);
    }

    [Fact]
    public void All_missing_required_fields_are_reported()
    {
        var error = CustomerValidator.Validate(["", "", "", "", "", "", "", ""], Today, out _);
        foreach (var field in new[] { "Customer ID", "First Name", "Last Name", "National ID", "Email", "Birth Date", "Created Date" })
            Assert.Contains($"{field} is required", error);
        Assert.DoesNotContain("Phone", error);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("a b@c.com")]
    public void Invalid_email_is_rejected(string email) =>
        Assert.Contains("Email format is invalid", CustomerValidator.Validate(Row(email: email), Today, out _));

    [Fact]
    public void Invalid_phone_is_rejected() =>
        Assert.Contains("Phone format is invalid", CustomerValidator.Validate(Row(phone: "12345"), Today, out _));

    [Theory]
    [InlineData("2030-01-01", "2024-01-01", "Birth Date cannot be in the future")]
    [InlineData("1800-01-01", "2024-01-01", "older than 120 years")]
    [InlineData("31/12/1990", "2024-01-01", "Birth Date must be a valid date")]
    [InlineData("1990-01-01", "2027-01-01", "Created Date cannot be in the future")]
    [InlineData("1990-01-01", "1980-01-01", "Created Date cannot be before Birth Date")]
    public void Date_rules(string birth, string created, string expected) =>
        Assert.Contains(expected, CustomerValidator.Validate(Row(birth: birth, created: created), Today, out _));

    [Fact]
    public void Wrong_column_count_is_rejected() =>
        Assert.Equal("Expected 8 columns but found 3", CustomerValidator.Validate(["a", "b", "c"], Today, out _));

    [Fact]
    public void Multiple_errors_are_joined()
    {
        var error = CustomerValidator.Validate(Row(email: "x", tc: "1"), Today, out _);
        Assert.Contains("National ID", error);
        Assert.Contains("Email", error);
        Assert.Contains("; ", error);
    }

    [Fact]
    public void Header_validation()
    {
        Assert.Null(CustomerValidator.ValidateHeader(["\uFEFFcustomer id", " First Name", "Last Name", "National ID", "Email", "Phone", "Birth Date", "Created Date"]));
        Assert.NotNull(CustomerValidator.ValidateHeader(["Id", "Name"]));
        Assert.NotNull(CustomerValidator.ValidateHeader(null));
    }
}