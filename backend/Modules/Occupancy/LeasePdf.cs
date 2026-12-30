using System.Buffers.Text;
using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Occupancy;

internal static class LeasePdf
{
    public const int MaxSize = 2_097_152;

    public static DomainException InvalidFile() =>
        new(400, "invalid_file", "Upload a PDF document up to 2 MiB.");

    public static bool HasExpectedStructure(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 9 || !bytes.StartsWith("%PDF-"u8) || !IsLineEnd(bytes[8]))
            return false;
        if (!(bytes[5] == '1' && bytes[6] == '.' && bytes[7] is >= (byte)'0' and <= (byte)'7') &&
            !bytes[5..8].SequenceEqual("2.0"u8))
            return false;

        var end = bytes.TrimEnd(" \t\r\n"u8);
        if (!end.EndsWith("%%EOF"u8)) return false;
        var beforeEof = end[..^5];
        if (beforeEof.IsEmpty || !IsLineEnd(beforeEof[^1])) return false;
        var offsetLine = beforeEof.TrimEnd(" \t\r\n"u8);
        var lineStart = offsetLine.LastIndexOfAny((byte)'\r', (byte)'\n');
        if (lineStart < 0) return false;
        var digits = offsetLine[(lineStart + 1)..].Trim(" \t"u8);
        if (digits.IsEmpty || digits[0] is < (byte)'0' or > (byte)'9' ||
            !Utf8Parser.TryParse(digits, out int offset, out var consumed) || consumed != digits.Length)
            return false;
        var marker = offsetLine[..lineStart].TrimEnd(" \t\r\n"u8);
        if (!marker.EndsWith("startxref"u8) || marker.Length < 10 || !IsLineEnd(marker[^10]) ||
            offset < 9 || offset >= marker.Length - 9)
            return false;

        var target = bytes[offset..(marker.Length - 9)];
        if (target.Length > 4 && target.StartsWith("xref"u8) && IsLineEnd(target[4]))
            return true;
        // PDF 1.5+ may point to an indirect cross-reference stream instead of a table.
        return ReadNumber(ref target) && ReadNumber(ref target) && target.Length > 3 &&
            target.StartsWith("obj"u8) && (IsWhitespace(target[3]) || target[3] == '<');
    }

    private static bool ReadNumber(ref ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty || value[0] is < (byte)'0' or > (byte)'9' ||
            !Utf8Parser.TryParse(value, out int _, out var count) || count >= value.Length || !IsWhitespace(value[count]))
            return false;
        do { count++; } while (count < value.Length && IsWhitespace(value[count]));
        value = value[count..];
        return true;
    }

    private static bool IsWhitespace(byte value) =>
        value is 0 or (byte)'\t' or (byte)'\f' or (byte)' ' || IsLineEnd(value);

    private static bool IsLineEnd(byte value) => value is (byte)'\r' or (byte)'\n';
}
