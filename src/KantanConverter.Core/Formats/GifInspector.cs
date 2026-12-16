namespace KantanConverter.Core.Formats;

/// <summary>
/// Walks the GIF block structure to tell an animation from a still image. Image data is skipped
/// (sub-block lengths only), so even large files are checked quickly.
/// </summary>
public static class GifInspector
{
    const int Extension = 0x21;
    const int ImageDescriptor = 0x2C;
    const int Trailer = 0x3B;

    /// <summary>True when the stream holds a GIF with two or more frames. Broken data counts the frames read so far.</summary>
    public static bool HasMultipleFrames(Stream stream)
    {
        try
        {
            var header = new byte[13];
            if (stream.ReadAtLeast(header, 13, throwOnEndOfStream: false) < 13) return false;
            if (header[0] != 'G' || header[1] != 'I' || header[2] != 'F') return false;
            SkipColorTable(stream, header[10]);

            var frames = 0;
            while (true)
            {
                switch (stream.ReadByte())
                {
                    case ImageDescriptor:
                        if (++frames >= 2) return true;
                        var descriptor = new byte[9];
                        if (stream.ReadAtLeast(descriptor, 9, throwOnEndOfStream: false) < 9) return false;
                        SkipColorTable(stream, descriptor[8]);
                        stream.ReadByte(); // LZW minimum code size
                        SkipSubBlocks(stream);
                        break;
                    case Extension:
                        stream.ReadByte(); // label
                        SkipSubBlocks(stream);
                        break;
                    case Trailer:
                    default: // end of stream or junk
                        return false;
                }
            }
        }
        catch (IOException)
        {
            return false;
        }
    }

    static void SkipColorTable(Stream stream, byte packed)
    {
        if ((packed & 0x80) != 0) Skip(stream, 3 * (1 << ((packed & 0x07) + 1)));
    }

    static void SkipSubBlocks(Stream stream)
    {
        int size;
        while ((size = stream.ReadByte()) > 0) Skip(stream, size);
    }

    static void Skip(Stream stream, int count)
    {
        if (stream.CanSeek) stream.Seek(count, SeekOrigin.Current);
        else stream.ReadExactly(new byte[count]);
    }
}
