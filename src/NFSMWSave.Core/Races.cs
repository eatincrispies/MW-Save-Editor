using System.Reflection;

namespace NFSMWSave.Core;

[Flags]
public enum RaceFlags : uint
{
    QuickRaceCompleted = 1,
    CareerCompleted = 2,
    QuickRaceUnlocked = 4,
    CareerUnlocked = 8,
    OnlineUnlocked = 16,
}

public sealed class RaceRecord
{
    private readonly SaveBuffer _d;
    private readonly int _at;

    internal RaceRecord(SaveBuffer d, int at, string id, bool custom)
    {
        _d = d;
        _at = at;
        Id = id;
        IsCustom = custom;
        var dot = id.IndexOf('.');
        Group = dot > 0 && int.TryParse(id[..dot], out var group) ? group : 0;
    }

    public string Id { get; }
    public int Group { get; }
    public bool IsCustom { get; }
    public bool IsBlacklist => !IsCustom && Group is >= Career.FirstRank and <= Career.LastRank;

    public RaceFlags Flags
    {
        get => (RaceFlags)_d.U32(_at + 4);
        set => _d.U32(_at + 4, (uint)value);
    }

    public bool Has(RaceFlags flag) => (Flags & flag) != 0;

    public void Set(RaceFlags flag, bool on) => Flags = on ? Flags | flag : Flags & ~flag;
}

public sealed class RaceTable
{
    private static readonly Dictionary<uint, string> Names = LoadNames();

    private readonly SaveBuffer _d;
    private readonly Dictionary<uint, string> _custom = [];

    public RaceTable(SaveBuffer d)
    {
        _d = d;
        Races = Scan();
    }

    public int CustomCount => Races.Count(r => r.IsCustom);

    public void UseGameEvents(IEnumerable<string> eventIds)
    {
        _custom.Clear();
        foreach (var id in eventIds)
        {
            var hash = AttribHash.Of(id);
            if (!Names.ContainsKey(hash))
            {
                _custom.TryAdd(hash, id);
            }
        }
        Races = Scan();
    }

    private List<RaceRecord> Scan()
    {
        var count = Math.Min(_d.U32(_d.Map.RaceCount), (uint)Layout.MaxRaces);
        var races = new List<RaceRecord>();
        for (var i = 0; i < count; i++)
        {
            var at = _d.Map.Races + i * Layout.RaceSize;
            var hash = _d.U32(at);
            if (Names.TryGetValue(hash, out var id))
            {
                races.Add(new RaceRecord(_d, at, id, false));
            }
            else if (_custom.TryGetValue(hash, out var custom))
            {
                races.Add(new RaceRecord(_d, at, custom, true));
            }
        }
        return races.OrderBy(r => SortKey(r.Id)).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<RaceRecord> Races { get; private set; }

    public void UnlockAllQuickRaces()
    {
        foreach (var race in Races)
        {
            race.Set(RaceFlags.QuickRaceUnlocked, true);
        }
    }

    private static long SortKey(string id)
    {
        long key = 0;
        var parts = id.Replace(".r", "").Split('.');
        for (var i = 0; i < 3; i++)
        {
            key = key * 1000 + (i < parts.Length && int.TryParse(parts[i], out var v) ? v : 999);
        }
        return key;
    }

    private static Dictionary<uint, string> LoadNames()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Races.txt")!;
        using var reader = new StreamReader(stream);
        var names = new Dictionary<uint, string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
            {
                names[AttribHash.Of(line)] = line;
            }
        }
        return names;
    }
}
