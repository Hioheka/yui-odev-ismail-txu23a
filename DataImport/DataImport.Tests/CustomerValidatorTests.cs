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
}