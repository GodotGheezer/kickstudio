using System.Text;

namespace KickStudio.Core.Images;

/// <summary>Writes 35-track 1541 disk images (.d64) holding PRG files.</summary>
public sealed class D64Image
{
    public const int Tracks = 35;
    public const int SectorSize = 256;
    public const int DirectoryTrack = 18;
    private const int FileInterleave = 10;
    private const int DirectoryInterleave = 3;

    private readonly byte[] _data;
    private readonly bool[][] _used;
    private readonly List<(int Track, int Sector)> _directory = [];
    private int _entries;

    public D64Image(string name, string id)
    {
        _data = new byte[TotalSectors * SectorSize];
        _used = Enumerable.Range(0, Tracks + 1).Select(t => new bool[t == 0 ? 0 : SectorsIn(t)]).ToArray();
        _used[DirectoryTrack][0] = true;
        _used[DirectoryTrack][1] = true;
        _directory.Add((DirectoryTrack, 1));
        var dir = Offset(DirectoryTrack, 1);
        _data[dir + 1] = 0xff;

        var bam = Offset(DirectoryTrack, 0);
        _data[bam] = DirectoryTrack;
        _data[bam + 1] = 1;
        _data[bam + 2] = 0x41; // 'A': 1541 format
        WritePadded(bam + 0x90, name, 16);
        _data[bam + 0xa0] = 0xa0;
        _data[bam + 0xa1] = 0xa0;
        WritePadded(bam + 0xa2, id, 2);
        _data[bam + 0xa4] = 0xa0;
        _data[bam + 0xa5] = (byte)'2';
        _data[bam + 0xa6] = (byte)'A';
        for (var i = 0xa7; i <= 0xaa; i++)
        {
            _data[bam + i] = 0xa0;
        }
    }

    public static int TotalSectors => Enumerable.Range(1, Tracks).Sum(SectorsIn);

    /// <summary>Data blocks still free (the directory track does not count, as on a real 1541).</summary>
    public int FreeBlocks => Enumerable.Range(1, Tracks).Where(t => t != DirectoryTrack).Sum(t => _used[t].Count(u => !u));

    public static int SectorsIn(int track) => track switch
    {
        <= 17 => 21,
        <= 24 => 19,
        <= 30 => 18,
        _ => 17,
    };

    public static int Offset(int track, int sector) =>
        (Enumerable.Range(1, track - 1).Sum(SectorsIn) + sector) * SectorSize;

    /// <summary>Adds a PRG file (load address included in <paramref name="contents"/>).</summary>
    public void AddFile(string name, byte[] contents)
    {
        var blocks = Math.Max(1, (contents.Length + 253) / 254);
        if (blocks > FreeBlocks)
        {
            throw new InvalidOperationException($"The disk is full: \"{name}\" needs {blocks} blocks and {FreeBlocks} are free.");
        }

        if (_entries >= 144)
        {
            throw new InvalidOperationException("The disk directory is full (144 files).");
        }

        var chain = new List<(int Track, int Sector)>();
        var last = (Track: 0, Sector: -FileInterleave);
        for (var b = 0; b < blocks; b++)
        {
            last = Allocate(last);
            chain.Add(last);
        }

        for (var b = 0; b < blocks; b++)
        {
            var offset = Offset(chain[b].Track, chain[b].Sector);
            var start = b * 254;
            var count = Math.Min(254, contents.Length - start);
            if (b + 1 < blocks)
            {
                _data[offset] = (byte)chain[b + 1].Track;
                _data[offset + 1] = (byte)chain[b + 1].Sector;
            }
            else
            {
                _data[offset] = 0;
                _data[offset + 1] = (byte)(Math.Max(count, 0) + 1);
            }

            if (count > 0)
            {
                Array.Copy(contents, start, _data, offset + 2, count);
            }
        }

        var entry = DirectoryEntry();
        _data[entry + 2] = 0x82; // closed PRG
        _data[entry + 3] = (byte)chain[0].Track;
        _data[entry + 4] = (byte)chain[0].Sector;
        WritePadded(entry + 5, name, 16);
        _data[entry + 30] = (byte)(blocks & 0xff);
        _data[entry + 31] = (byte)(blocks >> 8);
        _entries++;
    }

    public byte[] ToArray()
    {
        var bam = Offset(DirectoryTrack, 0);
        for (var t = 1; t <= Tracks; t++)
        {
            var e = bam + (t * 4);
            _data[e] = (byte)_used[t].Count(u => !u);
            for (var s = 0; s < 24; s++)
            {
                var free = s < _used[t].Length && !_used[t][s];
                if (free)
                {
                    _data[e + 1 + (s / 8)] |= (byte)(1 << (s % 8));
                }
                else
                {
                    _data[e + 1 + (s / 8)] &= (byte)~(1 << (s % 8));
                }
            }
        }

        return (byte[])_data.Clone();
    }

    /// <summary>Converts a file name to PETSCII as the 1541 shows it: upper case, unknown characters as '?'.</summary>
    public static byte[] ToPetscii(string text) =>
        text.ToUpperInvariant().Select(c => c is >= ' ' and <= ']' ? (byte)c : (byte)'?').ToArray();

    private void WritePadded(int offset, string text, int length)
    {
        var bytes = ToPetscii(text);
        for (var i = 0; i < length; i++)
        {
            _data[offset + i] = i < bytes.Length ? bytes[i] : (byte)0xa0;
        }
    }

    /// <summary>The next free sector after <paramref name="previous"/>, 1541 style: tracks 17 down to 1, then 19 up to 35.</summary>
    private (int Track, int Sector) Allocate((int Track, int Sector) previous)
    {
        var order = Enumerable.Range(1, 17).Reverse().Concat(Enumerable.Range(19, 17)).ToList();
        var startIndex = previous.Track == 0 ? 0 : order.IndexOf(previous.Track);
        for (var i = startIndex; i < order.Count; i++)
        {
            var t = order[i];
            var n = SectorsIn(t);
            var first = t == previous.Track ? (previous.Sector + FileInterleave) % n : 0;
            for (var k = 0; k < n; k++)
            {
                var s = (first + k) % n;
                if (!_used[t][s])
                {
                    _used[t][s] = true;
                    return (t, s);
                }
            }
        }

        throw new InvalidOperationException("The disk is full.");
    }

    private int DirectoryEntry()
    {
        var index = _entries % 8;
        if (index == 0 && _entries > 0)
        {
            var (t, s) = _directory[^1];
            var n = SectorsIn(DirectoryTrack);
            var next = -1;
            for (var k = 1; k <= n && next < 0; k++)
            {
                var candidate = (s + (DirectoryInterleave * k)) % n;
                if (!_used[DirectoryTrack][candidate])
                {
                    next = candidate;
                }
            }

            _used[DirectoryTrack][next] = true;
            var previous = Offset(t, s);
            _data[previous] = DirectoryTrack;
            _data[previous + 1] = (byte)next;
            var created = Offset(DirectoryTrack, next);
            _data[created + 1] = 0xff;
            _directory.Add((DirectoryTrack, next));
        }

        var (dt, ds) = _directory[^1];
        return Offset(dt, ds) + (index * 32);
    }
}
