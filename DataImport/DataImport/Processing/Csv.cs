using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;

namespace DataImport.Processing;

public static class Csv
{
    /// <summary>
    /// Opens a streaming CSV parser: the file is read record by record, never loaded into memory.
    /// Detects comma or semicolon (Excel TR export), strips the UTF-8 BOM, and handles quoted fields.
    /// Malformed quotes don't throw; the row simply fails validation later.
    /// </summary>
    public static CsvParser OpenParser(Stream stream) =>
        new(new StreamReader(stream, detectEncodingFromByteOrderMarks: true),
            new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                DetectDelimiter = true,
                DetectDelimiterValues = [",", ";"],
                BadDataFound = null,
            });
}