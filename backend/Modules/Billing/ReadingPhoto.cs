using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Billing;

internal static class ReadingPhoto
{
    public static string ContentType(byte[] content)
    {
        var bytes = content.AsSpan();
        if (bytes.Length is > 0 and <= 2_097_152)
        {
            if (bytes.Length >= 57 &&
                bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
                bytes.Slice(8, 8).SequenceEqual(new byte[] { 0, 0, 0, 13, 73, 72, 68, 82 }) &&
                bytes[^12..].SequenceEqual(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 }))
                return "image/png";
            if (bytes.Length >= 20 && bytes.StartsWith(new byte[] { 255, 216, 255 }) &&
                bytes[^2..].SequenceEqual(new byte[] { 255, 217 }))
                return "image/jpeg";
        }
        throw new DomainException(400, "invalid_photo", "Choose a PNG or JPEG photo up to 2 MiB.");
    }
}
