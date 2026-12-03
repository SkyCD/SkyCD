namespace SkyCD.Plugin.Release;

// ZipArchive exposes the stored checksum but does not verify it when reading entries.
// Keep this bootstrap tool dependency-free so it restores without caller feed credentials.
internal static class PackageCrc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(index =>
    {
        var value = (uint)index;
        for (var bit = 0; bit < 8; bit++)
            value = (value & 1) != 0 ? (value >> 1) ^ 0xedb88320u : value >> 1;
        return value;
    }).ToArray();

    public static (uint Checksum, long Length) Read(Stream stream, long limit)
    {
        var checksum = uint.MaxValue;
        var buffer = new byte[81920];
        long length = 0;
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            length += read;
            if (length > limit)
                throw new InvalidDataException("The package exceeds marketplace extraction limits.");
            for (var index = 0; index < read; index++)
                checksum = Table[(checksum ^ buffer[index]) & 0xff] ^ (checksum >> 8);
        }
        return (~checksum, length);
    }
}
