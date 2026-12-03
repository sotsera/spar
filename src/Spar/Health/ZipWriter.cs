using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Spar.Health;

/// <summary>
/// A zip archive written forward only, for <c>diagnostics.collect()</c> (decision "M3f: the system-services spike's
/// proposals", item 7): each entry deflated through <see cref="DeflateStream"/>, its CRC-32 and sizes in a data
/// descriptor after it, then the central directory. <c>ZipArchive</c> would do the same for about 1.1 MB of NativeAOT
/// executable; this costs the compressor alone. No ZIP64: the entries are the app's logs and crash records, far below
/// 4 GB, and an entry that would pass that limit is refused.
/// </summary>
internal sealed class ZipWriter(Stream output)
{
    // General purpose flags: 3 (sizes and CRC in a data descriptor after the data), 11 (names in UTF-8).
    private const ushort Flags = (1 << 3) | (1 << 11);
    private const ushort Deflate = 8;
    private const ushort VersionNeeded = 20;

    private const uint LocalHeaderSignature = 0x04034B50;
    private const uint DescriptorSignature = 0x08074B50;
    private const uint CentralHeaderSignature = 0x02014B50;
    private const uint EndSignature = 0x06054B50;

    private readonly List<Entry> _entries = [];
    private long _offset;

    /// <summary>Adds one entry named <paramref name="name"/> (forward slashes) with what <paramref name="source"/> holds.</summary>
    public async Task AddAsync(string name, Stream source, DateTime modified, CancellationToken cancellationToken)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var (time, date) = DosTime(modified);
        var start = _offset;
        await WriteAsync(LocalHeader(nameBytes, time, date), cancellationToken);
        await WriteAsync(nameBytes, cancellationToken);

        var counted = new CountingStream(output);
        var crc = new Crc32();
        long uncompressed = 0;
        await using (var deflate = new DeflateStream(counted, CompressionLevel.Optimal, leaveOpen: true))
        {
            var buffer = new byte[81_920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                crc.Append(buffer.AsSpan(0, read));
                uncompressed += read;
                await deflate.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }

        _offset += counted.Written;
        if (uncompressed > uint.MaxValue || counted.Written > uint.MaxValue || _offset > uint.MaxValue)
        {
            throw new IOException($"The entry {name} would pass the 4 GB limit of a zip without ZIP64.");
        }

        var entry = new Entry(nameBytes, time, date, crc.Value, (uint)counted.Written, (uint)uncompressed, (uint)start);
        _entries.Add(entry);
        await WriteAsync(Descriptor(entry), cancellationToken);
    }

    /// <summary>Adds one entry holding <paramref name="bytes"/>.</summary>
    public Task AddAsync(string name, byte[] bytes, DateTime modified, CancellationToken cancellationToken) =>
        AddAsync(name, new MemoryStream(bytes, writable: false), modified, cancellationToken);

    /// <summary>Writes the central directory and its end record; nothing may be added after it.</summary>
    public async Task FinishAsync(CancellationToken cancellationToken)
    {
        var directoryStart = _offset;
        foreach (var entry in _entries)
        {
            await WriteAsync(CentralHeader(entry), cancellationToken);
            await WriteAsync(entry.Name, cancellationToken);
        }

        var directorySize = _offset - directoryStart;
        await WriteAsync(End(_entries.Count, (uint)directorySize, (uint)directoryStart), cancellationToken);
        await output.FlushAsync(cancellationToken);
    }

    private async Task WriteAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        await output.WriteAsync(bytes, cancellationToken);
        _offset += bytes.Length;
    }

    private static byte[] LocalHeader(byte[] name, ushort time, ushort date)
    {
        var header = new byte[30];
        var span = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, LocalHeaderSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], Flags);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], Deflate);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], date);

        // CRC-32 and both sizes stay 0 here: they follow the data in its descriptor (flag bit 3).
        BinaryPrimitives.WriteUInt16LittleEndian(span[26..], (ushort)name.Length);
        return header;
    }

    private static byte[] Descriptor(Entry entry)
    {
        var descriptor = new byte[16];
        var span = descriptor.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, DescriptorSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], entry.Crc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], entry.Compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], entry.Uncompressed);
        return descriptor;
    }

    private static byte[] CentralHeader(Entry entry)
    {
        var header = new byte[46];
        var span = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, CentralHeaderSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], Flags);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], Deflate);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], entry.Time);
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..], entry.Date);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], entry.Crc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], entry.Compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], entry.Uncompressed);
        BinaryPrimitives.WriteUInt16LittleEndian(span[28..], (ushort)entry.Name.Length);

        // Extra field, comment, disk number, internal and external attributes stay 0.
        BinaryPrimitives.WriteUInt32LittleEndian(span[42..], entry.Offset);
        return header;
    }

    private static byte[] End(int count, uint directorySize, uint directoryStart)
    {
        var end = new byte[22];
        var span = end.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, EndSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], (ushort)count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], directorySize);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], directoryStart);
        return end;
    }

    /// <summary>MS-DOS time and date, which zip keeps in local time; before 1980 is written as 1980.</summary>
    private static (ushort Time, ushort Date) DosTime(DateTime modified)
    {
        var local = modified.Kind == DateTimeKind.Utc ? modified.ToLocalTime() : modified;
        if (local.Year < 1980)
        {
            local = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Local);
        }

        var time = (ushort)((local.Hour << 11) | (local.Minute << 5) | (local.Second / 2));
        var date = (ushort)(((local.Year - 1980) << 9) | (local.Month << 5) | local.Day);
        return (time, date);
    }

    private sealed record Entry(byte[] Name, ushort Time, ushort Date, uint Crc, uint Compressed, uint Uncompressed, uint Offset);

    /// <summary>Passes writes through and counts them: the compressed size of the entry being written.</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Written += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            Written += buffer.Length;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken);
            Written += buffer.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }
}

/// <summary>The CRC-32 zip uses (the IEEE polynomial, reflected), table-driven.</summary>
internal sealed class Crc32
{
    private static readonly uint[] Table = CreateTable();

    private uint _crc = 0xFFFFFFFF;

    /// <summary>The checksum of everything appended so far.</summary>
    public uint Value => ~_crc;

    public void Append(ReadOnlySpan<byte> bytes)
    {
        var crc = _crc;
        foreach (var value in bytes)
        {
            crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        _crc = crc;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < 256; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
