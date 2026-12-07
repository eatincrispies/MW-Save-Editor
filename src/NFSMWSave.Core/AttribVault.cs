using System.Buffers.Binary;
using System.Text;

namespace NFSMWSave.Core;

public sealed record AttribField(uint Key, uint Type, int Offset, int Size, int MaxCount, byte Flags)
{
    public bool InLayout => (Flags & 0x2) != 0;
    public bool IsArray => (Flags & 0x1) != 0;
}

public sealed class AttribCollection
{
    internal AttribCollection(AttribVault.Part part, uint key, uint classKey, uint parent, int layout, Dictionary<uint, (int At, ushort Flags)> entries)
    {
        Part = part;
        Key = key;
        Class = classKey;
        Parent = parent;
        Layout = layout;
        Entries = entries;
    }

    internal AttribVault.Part Part { get; }
    public uint Key { get; }
    public uint Class { get; }
    public uint Parent { get; }
    internal int Layout { get; }
    internal Dictionary<uint, (int At, ushort Flags)> Entries { get; }
    public IEnumerable<uint> EntryKeys => Entries.Keys;
}

public sealed class AttribVault
{
    private const uint PackMagic = 0x4B415056;
    private const uint PointerChunk = 0x5074724E;
    private const uint ExportChunk = 0x4578704E;
    private const uint ClassLoad = 0x5E970CBC;
    private const uint CollectionLoad = 0x8E112EB7;
    private const ushort PtrEnd = 0;
    private const ushort PtrNull = 1;
    private const ushort PtrTarget = 2;
    private const ushort PtrRelative = 3;

    internal sealed record Part(byte[] Bin, byte[] Vlt);

    private readonly Dictionary<uint, Dictionary<uint, AttribField>> _classes = [];
    private readonly Dictionary<(uint Class, uint Key), AttribCollection> _collections = [];

    private AttribVault()
    {
    }

    public IEnumerable<AttribCollection> Collections => _collections.Values;

    public static AttribVault Load(params string[] paths)
    {
        var vault = new AttribVault();
        foreach (var path in paths)
        {
            vault.Add(path);
        }
        return vault;
    }

    private void Add(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != PackMagic)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} isn't an attribute pack.");
        }
        var count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var entry = 0x10 + i * 20;
            if (entry + 20 > data.Length)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} is damaged.");
            }
            var binSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 4));
            var vltSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 8));
            var binAt = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 12));
            var vltAt = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 16));
            if (binAt < 0 || vltAt < 0 || binSize < 0 || vltSize < 0 || (long)binAt + binSize > data.Length || (long)vltAt + vltSize > data.Length)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} is damaged.");
            }
            Read(new Part(data.AsSpan(binAt, binSize).ToArray(), data.AsSpan(vltAt, vltSize).ToArray()));
        }
    }
    private void Read(Part part)
    {
        var chunks = new Dictionary<uint, (int At, int Size)>();
        for (var at = 0; at + 8 <= part.Vlt.Length;)
        {
            var id = BinaryPrimitives.ReadUInt32LittleEndian(part.Vlt.AsSpan(at));
            var size = BinaryPrimitives.ReadInt32LittleEndian(part.Vlt.AsSpan(at + 4));
            if (size < 8)
            {
                break;
            }
            chunks.TryAdd(id, (at, size));
            at += size;
        }
        if (!chunks.TryGetValue(PointerChunk, out var pointers) || !chunks.TryGetValue(ExportChunk, out var exports))
        {
            return;
        }
        var toVlt = false;
        for (var at = pointers.At + 8; at + 12 <= pointers.At + pointers.Size; at += 12)
        {
            var fixup = BinaryPrimitives.ReadInt32LittleEndian(part.Vlt.AsSpan(at));
            var type = BinaryPrimitives.ReadUInt16LittleEndian(part.Vlt.AsSpan(at + 4));
            var index = BinaryPrimitives.ReadUInt16LittleEndian(part.Vlt.AsSpan(at + 6));
            var destination = BinaryPrimitives.ReadUInt32LittleEndian(part.Vlt.AsSpan(at + 8));
            if (type == PtrEnd)
            {
                break;
            }
            if (type == PtrTarget)
            {
                toVlt = index == 0;
                continue;
            }
            var target = toVlt ? part.Vlt : part.Bin;
            if ((type == PtrRelative || type == PtrNull) && fixup >= 0 && fixup + 4 <= target.Length)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(fixup), type == PtrNull ? 0 : destination);
            }
        }
        var exportCount = BinaryPrimitives.ReadInt32LittleEndian(part.Vlt.AsSpan(exports.At + 8));
        var pending = new List<int>();
        for (var i = 0; i < exportCount; i++)
        {
            var row = exports.At + 12 + i * 20;
            if (row + 20 > part.Vlt.Length)
            {
                break;
            }
            var type = BinaryPrimitives.ReadUInt32LittleEndian(part.Vlt.AsSpan(row + 4));
            var offset = BinaryPrimitives.ReadInt32LittleEndian(part.Vlt.AsSpan(row + 16));
            if (type == ClassLoad)
            {
                ReadClass(part, offset);
            }
            else if (type == CollectionLoad)
            {
                pending.Add(offset);
            }
        }
        foreach (var offset in pending)
        {
            ReadCollection(part, offset);
        }
    }

    private void ReadClass(Part part, int at)
    {
        var vlt = part.Vlt;
        var key = BinaryPrimitives.ReadUInt32LittleEndian(vlt.AsSpan(at));
        var count = BinaryPrimitives.ReadInt32LittleEndian(vlt.AsSpan(at + 8));
        var definitions = BinaryPrimitives.ReadInt32LittleEndian(vlt.AsSpan(at + 12));
        var bin = part.Bin;
        var fields = new Dictionary<uint, AttribField>();
        for (var i = 0; i < count; i++)
        {
            var row = definitions + i * 16;
            if (row < 0 || row + 16 > bin.Length)
            {
                break;
            }
            var field = new AttribField(
                BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(row)),
                BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(row + 4)),
                BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(row + 8)),
                BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(row + 10)),
                BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(row + 12)),
                bin[row + 14]);
            fields[field.Key] = field;
        }
        _classes[key] = fields;
    }

    private void ReadCollection(Part part, int at)
    {
        var vlt = part.Vlt;
        var key = BinaryPrimitives.ReadUInt32LittleEndian(vlt.AsSpan(at));
        var classKey = BinaryPrimitives.ReadUInt32LittleEndian(vlt.AsSpan(at + 4));
        var parent = BinaryPrimitives.ReadUInt32LittleEndian(vlt.AsSpan(at + 8));
        var entries = BinaryPrimitives.ReadInt32LittleEndian(vlt.AsSpan(at + 20));
        var types = BinaryPrimitives.ReadInt32LittleEndian(vlt.AsSpan(at + 24));
        var layout = BinaryPrimitives.ReadInt32LittleEndian(vlt.AsSpan(at + 28));
        if (entries is < 0 or > 10000 || types is < 0 or > 1000)
        {
            return;
        }
        var table = new Dictionary<uint, (int, ushort)>();
        var first = at + 32 + types * 4;
        for (var i = 0; i < entries; i++)
        {
            var row = first + i * 12;
            if (row + 12 > vlt.Length)
            {
                break;
            }
            table[BinaryPrimitives.ReadUInt32LittleEndian(vlt.AsSpan(row))] = (row + 4, BinaryPrimitives.ReadUInt16LittleEndian(vlt.AsSpan(row + 10)));
        }
        _collections[(classKey, key)] = new AttribCollection(part, key, classKey, parent, layout, table);
    }

    public AttribCollection? Find(uint classKey, uint key) => _collections.GetValueOrDefault((classKey, key));

    public IEnumerable<AttribCollection> OfClass(uint classKey) => _collections.Values.Where(c => c.Class == classKey);

    public AttribField? Field(uint classKey, uint fieldKey) => _classes.TryGetValue(classKey, out var fields) ? fields.GetValueOrDefault(fieldKey) : null;

    private (Part Part, byte[] Data, int At)? Locate(AttribCollection collection, uint fieldKey, int index)
    {
        var field = Field(collection.Class, fieldKey);
        if (field is null)
        {
            return null;
        }
        for (var current = collection; current is not null; current = current.Parent == 0 ? null : Find(current.Class, current.Parent))
        {
            if (field.InLayout)
            {
                if (current.Layout <= 0)
                {
                    continue;
                }
                var at = current.Layout + field.Offset;
                if (field.IsArray)
                {
                    var bin = current.Part.Bin;
                    var count = BinaryPrimitives.ReadUInt16LittleEndian(bin.AsSpan(at + 2));
                    return index < count ? (current.Part, bin, at + 8 + index * field.Size) : null;
                }
                return index == 0 ? (current.Part, current.Part.Bin, at) : null;
            }
            if (!current.Entries.TryGetValue(fieldKey, out var entry))
            {
                continue;
            }
            var inline = field.Size <= 4 && !field.IsArray;
            if (inline)
            {
                return index == 0 ? (current.Part, current.Part.Vlt, entry.At) : null;
            }
            var pointer = BinaryPrimitives.ReadInt32LittleEndian(current.Part.Vlt.AsSpan(entry.At));
            var data = current.Part.Bin;
            if (pointer <= 0 || pointer >= data.Length)
            {
                return null;
            }
            if (field.IsArray)
            {
                var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pointer + 2));
                var size = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pointer + 4));
                return index < count ? (current.Part, data, pointer + 8 + index * size) : null;
            }
            return index == 0 ? (current.Part, data, pointer) : null;
        }
        return null;
    }

    public int Count(AttribCollection collection, uint fieldKey)
    {
        var field = Field(collection.Class, fieldKey);
        if (field is null || !field.IsArray)
        {
            return Locate(collection, fieldKey, 0) is null ? 0 : 1;
        }
        for (var current = collection; current is not null; current = current.Parent == 0 ? null : Find(current.Class, current.Parent))
        {
            if (field.InLayout && current.Layout > 0)
            {
                return BinaryPrimitives.ReadUInt16LittleEndian(current.Part.Bin.AsSpan(current.Layout + field.Offset + 2));
            }
            if (!field.InLayout && current.Entries.TryGetValue(fieldKey, out var entry))
            {
                var pointer = BinaryPrimitives.ReadInt32LittleEndian(current.Part.Vlt.AsSpan(entry.At));
                return pointer > 0 && pointer + 4 <= current.Part.Bin.Length ? BinaryPrimitives.ReadUInt16LittleEndian(current.Part.Bin.AsSpan(pointer + 2)) : 0;
            }
        }
        return 0;
    }

    public uint? U32(AttribCollection collection, uint fieldKey, int index = 0, int add = 0) =>
        Locate(collection, fieldKey, index) is { } spot && spot.At + add + 4 <= spot.Data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(spot.Data.AsSpan(spot.At + add)) : null;

    public byte? U8(AttribCollection collection, uint fieldKey, int index = 0) =>
        Locate(collection, fieldKey, index) is { } spot && spot.At < spot.Data.Length ? spot.Data[spot.At] : null;

    public string? Text(AttribCollection collection, uint fieldKey, int index = 0)
    {
        var field = Field(collection.Class, fieldKey);
        if (field is null || Locate(collection, fieldKey, index) is not { } spot)
        {
            return null;
        }
        var add = field.Size >= 16 ? 12 : 0;
        if (spot.At + add + 4 > spot.Data.Length)
        {
            return null;
        }
        var pointer = BinaryPrimitives.ReadInt32LittleEndian(spot.Data.AsSpan(spot.At + add));
        var bin = spot.Part.Bin;
        if (pointer <= 0 || pointer >= bin.Length)
        {
            return null;
        }
        var end = Array.IndexOf(bin, (byte)0, pointer);
        return end < 0 ? null : Encoding.Latin1.GetString(bin, pointer, end - pointer);
    }
}
