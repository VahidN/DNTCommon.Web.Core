using System.IO.Compression;
using System.Security;
using System.Text;

namespace DNTCommon.Web.Core;

public static class XlsxUtils
{
    private static readonly Dictionary<XlsxColumnAggregateFunction, string> RowFunctions = new()
    {
        {
            XlsxColumnAggregateFunction.Average, "average"
        },
        {
            XlsxColumnAggregateFunction.Maximum, "max"
        },
        {
            XlsxColumnAggregateFunction.Minimum, "min"
        },
        {
            XlsxColumnAggregateFunction.StdDev, "stdDev"
        },
        {
            XlsxColumnAggregateFunction.Sum, "sum"
        },
        {
            XlsxColumnAggregateFunction.Variance, "var"
        }
    };

    public static bool IsByteArrayImageField(this XlsxCell item)
        => item is { RawValue: byte[], IsByteArrayImage: true };

    public static bool IsImageFilePathField(this XlsxCell item) => item is { RawValue: byte[], IsImageFilePath: true };

    public static string GetHorizontalAlignment(this XlsxHorizontalAlignment horizontalAlignment)
        => horizontalAlignment switch
        {
            XlsxHorizontalAlignment.Left => "left",
            XlsxHorizontalAlignment.Right => "right",
            XlsxHorizontalAlignment.Justified => "justify",
            _ => "center"
        };

    public static string? GetColumnAggregateFunction(this XlsxColumnAggregateFunction? cellColumnAggregateFunction)
    {
        if (cellColumnAggregateFunction.HasValue &&
            RowFunctions.TryGetValue(cellColumnAggregateFunction.Value, out var funcName))
        {
            return funcName;
        }

        return null;
    }

    public static string GetColumnLetter(this int colIndex)
    {
        var colName = "";

        while (colIndex > 0)
        {
            var modulo = (colIndex - 1) % 26;
#pragma warning disable S1643
            colName = Convert.ToChar('A' + modulo) + colName;
#pragma warning restore S1643
            colIndex = (colIndex - modulo) / 26;
        }

        return colName;
    }

    public static int GetSubtotalFunctionCode(this string? func)
        => func switch
        {
            "average" => 101,
            "count" => 103,
            "max" => 104,
            "min" => 105,
            "stdDev" => 107,
            "sum" => 109,
            "var" => 110,
            _ => 109
        };

    public static string EscapeXml(this string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var clean = new string([
            .. text.Where(static c => c is (char)0x9 or (char)0xA or (char)0xD or >= (char)0x20 and <= (char)0xD7FF or
                >= (char)0xE000 and <= (char)0xFFFD)
        ]);

        return SecurityElement.Escape(clean);
    }

    public static string EscapeFormulaBracket(this string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Replace(oldValue: "'", newValue: "''", StringComparison.Ordinal)
            .Replace(oldValue: "#", newValue: "'#", StringComparison.Ordinal);
    }

    public static string ToSafeString(this object? data, string nullValue = "")
        => data is null ? nullValue : string.Create(CultureInfo.InvariantCulture, $"{data}").Trim();

    public static string SanitizeSheetName(this string name)
    {
        var invalid = new[]
        {
            '\\',
            '/',
            '?',
            '*',
            '[',
            ']',
            ':'
        };

        var clean = new string([.. name.Where(c => !invalid.Contains(c))]);

        return clean.Length > 31 ? clean[..31] : clean;
    }

    public static void WriteTextEntry(this ZipArchive archive, string path, string content)
    {
        ArgumentNullException.ThrowIfNull(archive);

        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);

        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        writer.Write(content);
    }

    public static void WriteBinaryEntry(this ZipArchive archive, string path, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(data);

        var entry = archive.CreateEntry(path, CompressionLevel.NoCompression);

        using var stream = entry.Open();

        stream.Write(data, offset: 0, data.Length);
    }

    /// <summary>
    ///     استخراج ابعاد PNG، JPEG، GIF و BMP مستقیماً از هدر بایت‌ها بدون نیاز به System.Drawing
    /// </summary>
    public static ImageDimensions ParseImageDimensions(this byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        // 1. PNG Signature: 89 50 4E 47 0D 0A 1A 0A (Big-Endian)
        if (data.Length >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
        {
            var width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
            var height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];

            return new ImageDimensions(width, height, extension: "png");
        }

        // 2. JPEG Signature: FF D8 (Big-Endian SOF0/SOF2)
        if (data is [0xFF, 0xD8, _, _, ..])
        {
            var i = 2;

            while (i + 9 < data.Length)
            {
                if (data[i] != 0xFF)
                {
                    break;
                }

                var marker = data[i + 1];
                var blockLength = (data[i + 2] << 8) | data[i + 3];

                if (marker is 0xC0 or 0xC2)
                {
                    var height = (data[i + 5] << 8) | data[i + 6];
                    var width = (data[i + 7] << 8) | data[i + 8];

                    return new ImageDimensions(width, height, extension: "jpg");
                }

                i += 2 + blockLength;
            }
        }

        // 3. GIF Signature: "GIF87a" or "GIF89a" (Little-Endian)
        if (data.Length >= 10 && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38)
        {
            var width = data[6] | (data[7] << 8);
            var height = data[8] | (data[9] << 8);

            return new ImageDimensions(width, height, extension: "gif");
        }

        // 4. BMP Signature: "BM" (42 4D) (Little-Endian DIB Header)
        if (data.Length >= 26 && data[0] == 0x42 && data[1] == 0x4D)
        {
            var dibHeaderSize = BitConverter.ToInt32(data, startIndex: 14);

            if (dibHeaderSize >= 40) // BITMAPINFOHEADER / V4 / V5
            {
                var width = BitConverter.ToInt32(data, startIndex: 18);
                var height = Math.Abs(BitConverter.ToInt32(data, startIndex: 22));

                return new ImageDimensions(width, height, extension: "bmp");
            }

            if (dibHeaderSize == 12 && data.Length >= 22) // BITMAPCOREHEADER
            {
                int width = BitConverter.ToInt16(data, startIndex: 18);
                int height = Math.Abs(BitConverter.ToInt16(data, startIndex: 20));

                return new ImageDimensions(width, height, extension: "bmp");
            }
        }

        return new ImageDimensions(width: 0, height: 0, extension: null);
    }
}
