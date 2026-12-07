namespace NFSMWSave.Core;

public sealed record StockCar(uint VehicleKey, uint FeKey, string Model, uint Filter);

public sealed class GameInstall
{
    private const uint FilterStock = 1;
    private const uint FilterDebug = 0x20;
    private const uint RegionAmerica = 0x10000;
    private const int DebugRegion = 3;
    private const int AllPlay = 3;
    private const int MaxEventIdLength = 9;
    private static readonly Dictionary<uint, int> DefaultPlays = new() { [0x4172A071] = 3, [0xEB516DD1] = 1, [0x59D806C5] = 2 };

    private GameInstall(string folder, IReadOnlyList<string> eventIds, IReadOnlyList<TraxSong> songs, IReadOnlyList<int> songPlays, IReadOnlyList<StockCar> cars)
    {
        Folder = folder;
        EventIds = eventIds;
        Songs = songs;
        SongPlays = songPlays;
        Cars = cars;
    }

    public string Folder { get; }
    public IReadOnlyList<string> EventIds { get; }
    public IReadOnlyList<TraxSong> Songs { get; }
    public IReadOnlyList<int> SongPlays { get; }
    public IReadOnlyList<StockCar> Cars { get; }

    public bool HasStockSongs => Songs.Count == GameOptions.Songs.Count && Songs.Select(s => s.Title).SequenceEqual(GameOptions.Songs.Select(s => s.Title), StringComparer.OrdinalIgnoreCase);

    public static bool IsGameFolder(string folder) => File.Exists(Path.Combine(folder, "GLOBAL", "attributes.bin")) && File.Exists(Path.Combine(folder, "GLOBAL", "gameplay.bin"));

    public static GameInstall Load(string folder)
    {
        if (!IsGameFolder(folder))
        {
            throw new InvalidDataException("That folder doesn't have GLOBAL\\attributes.bin and GLOBAL\\gameplay.bin. Pick the folder that has speed.exe in it.");
        }
        var files = new[] { "attributes.bin", "fe_attrib.bin", "gameplay.bin" }.Select(name => Path.Combine(folder, "GLOBAL", name)).Where(File.Exists).ToArray();
        var vault = AttribVault.Load(files);
        var (songs, plays) = ReadSongs(vault);
        return new GameInstall(folder, ReadEvents(vault), songs, plays, ReadCars(vault));
    }

    private static uint H(string text) => AttribHash.Of(text);

    private static List<string> ReadEvents(AttribVault vault)
    {
        var eventId = H("EventID");
        var ids = new List<string>();
        foreach (var race in vault.OfClass(H("gameplay")))
        {
            if (race.EntryKeys.Contains(eventId) && vault.Text(race, eventId) is { Length: > 0 and <= MaxEventIdLength } id && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    private static (List<TraxSong>, List<int>) ReadSongs(AttribVault vault)
    {
        var songs = new List<TraxSong>();
        var plays = new List<int>();
        var mapping = H("PFMapping");
        if (vault.Find(H("audiosystem"), H("mwlicensedmusic")) is not { } audio)
        {
            return (songs, plays);
        }
        var count = Math.Min(vault.Count(audio, mapping), GameOptions.MaxPlaylist);
        for (var i = 0; i < count; i++)
        {
            var song = vault.U32(audio, mapping, i) is { } cls && vault.U32(audio, mapping, i, 4) is { } key ? vault.Find(cls, key) : null;
            var title = song is null ? null : vault.Text(song, H("SongName"))?.Trim();
            var artist = song is null ? null : vault.Text(song, H("Artist"))?.Trim();
            songs.Add(new TraxSong(string.IsNullOrEmpty(title) ? $"Song {i + 1}" : title, artist ?? ""));
            plays.Add(song is not null && vault.U32(song, H("DefPlay")) is { } play && DefaultPlays.TryGetValue(play, out var value) ? value : AllPlay);
        }
        return (songs, plays);
    }

    private static List<StockCar> ReadCars(AttribVault vault)
    {
        var cars = new List<StockCar>();
        var frontend = H("frontend");
        foreach (var car in vault.OfClass(H("pvehicle")))
        {
            if (vault.U8(car, H("PlayerUsable")) is not { } usable || usable == 0)
            {
                continue;
            }
            var model = vault.Text(car, H("MODEL"));
            if (string.IsNullOrEmpty(model) || vault.U32(car, H("frontend"), 0, 4) is not { } feKey || feKey == 0)
            {
                continue;
            }
            var fe = vault.Find(frontend, feKey);
            var region = fe is null ? 0 : (int)(vault.U32(fe, H("region")) ?? 0);
            var customizable = fe is not null && (vault.U8(fe, H("IsCustomizable")) ?? 0) != 0;
            var filter = region is >= 0 and <= DebugRegion ? RegionAmerica << region : 0;
            filter |= region == DebugRegion || !customizable ? FilterDebug : FilterStock;
            cars.Add(new StockCar(car.Key, feKey, model, filter));
        }
        return cars;
    }
}
