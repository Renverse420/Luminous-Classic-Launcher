using System.Buffers.Binary;
using System.IO.Compression;

namespace WheelWizard.Native;

/// <summary>
/// Opens a zip glued to the end of another file. WiiCompiled-Setup.exe is its setup program, then the payload zip (Toolkit,
/// BuildWorkspace, ...), then a 24-byte trailer: "MKWCPAY1", the zip's offset and its length (two little-endian Int64s), which
/// is how WiiCompiled's own setup finds it. The zip's offsets count from its own start, so it is read through a window there.
/// Without the trailer the zip is found from its end record.
/// </summary>
public static class AppendedZip
{
    private const int EndRecordSize = 22;
    private const int MaxCommentSize = 0xFFFF;
    private const int TrailerSize = 24;
    private static ReadOnlySpan<byte> TrailerMagic => "MKWCPAY1"u8;

    /// <summary>Takes ownership of <paramref name="file"/>: the archive closes it, and so does a failure here.</summary>
    public static ZipArchive Open(Stream file)
    {
        try
        {
            var (start, zipLength) = FindZip(file);
            return new ZipArchive(new WindowStream(file, start, zipLength), ZipArchiveMode.Read, leaveOpen: false);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public static long FindZipStart(Stream file) => FindZip(file).Start;

    /// <summary>Where the zip is in <paramref name="file"/>: from WiiCompiled's trailer, or from the zip's end record.</summary>
    public static (long Start, long Length) FindZip(Stream file)
    {
        var length = file.Length;
        if (length >= TrailerSize)
        {
            var trailer = new byte[TrailerSize];
            file.Seek(length - TrailerSize, SeekOrigin.Begin);
            file.ReadExactly(trailer);
            if (trailer.AsSpan(0, 8).SequenceEqual(TrailerMagic))
            {
                var offset = BinaryPrimitives.ReadInt64LittleEndian(trailer.AsSpan(8));
                var zipLength = BinaryPrimitives.ReadInt64LittleEndian(trailer.AsSpan(16));
                if (offset < 0 || zipLength <= 0 || offset + zipLength > length - TrailerSize)
                    throw new InvalidDataException("The payload trailer points outside the file.");
                return (offset, zipLength);
            }
        }
        var start = FindZipStartFromEndRecord(file);
        return (start, length - start);
    }

    /// <summary>The end record's place minus the central directory's size and offset; the record must end the file.</summary>
    private static long FindZipStartFromEndRecord(Stream file)
    {
        var length = file.Length;
        var tailLength = (int)Math.Min(length, EndRecordSize + MaxCommentSize);
        if (tailLength < EndRecordSize)
            throw new InvalidDataException("The file is too small to hold a zip.");
        var tail = new byte[tailLength];
        file.Seek(length - tailLength, SeekOrigin.Begin);
        file.ReadExactly(tail);
        for (var i = tailLength - EndRecordSize; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != 0x06054B50)
                continue;
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20));
            if (i + EndRecordSize + commentLength != tailLength)
                continue; // the signature's bytes inside some other data
            var directorySize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 12));
            var directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 16));
            if (directorySize == uint.MaxValue || directoryOffset == uint.MaxValue)
                throw new InvalidDataException("The glued zip is a ZIP64 archive, which this reader does not handle.");
            var endRecord = length - tailLength + i;
            var start = endRecord - directorySize - directoryOffset;
            if (start < 0)
                throw new InvalidDataException("The zip's end record points before the file's start.");
            return start;
        }
        throw new InvalidDataException("No zip was found at the end of the file.");
    }

    /// <summary>A read-only view of [start, start + length) of another stream.</summary>
    private sealed class WindowStream(Stream inner, long start, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = Math.Clamp(value, 0, length);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var left = length - _position;
            if (left <= 0)
                return 0;
            if (buffer.Length > left)
                buffer = buffer[..(int)left];
            inner.Seek(start + _position, SeekOrigin.Begin);
            var read = inner.Read(buffer);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset,
            };
            return _position;
        }

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
