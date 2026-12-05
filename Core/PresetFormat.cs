using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XSkillSpeak.Core;

public enum NodeKind { Group, Theme, Trigger }
public enum CommandChannel { NativeMacro, ChatEntry }
public enum TriggerTiming { Confirmed, Attempted }
public enum Dimension
{
    State, Weather, Territory, Map, House, Emote, Job, Time, PreciseTime,
    World, Gearset, NearbyPlayer, OnlineStatus, Mount
}

public enum PlayerState
{
    Floating, Swimming, Diving, MountedOnGround, FlyingInAir, FlyingUnderwater,
    WadingInWater, WatchingCutscene, InCombat, Dead, Crafting, WeaponDrawn
}

public enum EorzeaPeriod { Dawn, Morning, Day, Dusk, Evening, Night }
public enum FilterMode { Any, All }

public sealed record Selection(string[] Include, string[] Exclude);
public sealed record TimeRange(int StartMinute, int EndMinute, bool Exclude = false);
public sealed record NearbyPlayer(string Name, float Distance, bool Exclude = false);
public sealed record ProviderFilter(string Plugin, string Condition, Selection Values);

public sealed record Conditions
{
    public Dictionary<Dimension, Selection> Values { get; init; } = [];
    public TimeRange[] PreciseTime { get; init; } = [];
    public NearbyPlayer[] NearbyPlayers { get; init; } = [];
    public ProviderFilter[] Providers { get; init; } = [];
}

public sealed record Trigger
{
    public uint ActionId { get; init; }
    public TriggerTiming Timing { get; init; }
    public CommandChannel Channel { get; init; }
    public string Commands { get; init; } = "";
    public Conditions Conditions { get; init; } = new();
    public bool Passthrough { get; init; }
    public int ActivationDelayMs { get; init; }
    public int DeactivationDelayMs { get; init; }
}

public sealed record PresetNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public NodeKind Kind { get; init; }
    public string Name { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public PresetNode[] Children { get; init; } = [];
    public Trigger? Trigger { get; init; }
}

public sealed record Options
{
    public bool Enabled { get; init; } = true;
    public bool AllowNegative { get; init; } = true;
    public bool UnifyJobs { get; init; }
    public Dimension[] DisabledDimensions { get; init; } = [];
    public string[] DisabledProviderConditions { get; init; } = [];
}

public sealed record PresetDocument
{
    public int Schema { get; init; } = 1;
    public long Revision { get; init; }
    public Options Options { get; init; } = new();
    public PresetNode[] Roots { get; init; } = [];
}

public sealed record CatalogEntry(string Value, string Name);
public sealed record SkillEntry(uint Id, string Name, string[] Jobs, bool IsPvP = false);
public sealed record GameCatalog(string Language, SkillEntry[] Skills, Dictionary<Dimension, CatalogEntry[]> Values,
    ProviderCatalog[] Providers);
public sealed record ProviderCatalog(string Plugin, string Condition, string Label, FilterMode Mode, CatalogEntry[] Values);

public static class PresetFormat
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static string[] CommandLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    public static void Validate(PresetDocument document)
    {
        if (document.Schema != 1 || document.Revision < 0 || document.Options is null || document.Roots is null)
            throw new InvalidDataException("Expected a version 1 preset document.");
        if (document.Options.DisabledDimensions is null || document.Options.DisabledProviderConditions is null
            || document.Options.DisabledDimensions.Any(value => !Enum.IsDefined(value))
            || document.Options.DisabledProviderConditions.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid condition switches.");

        var ids = new HashSet<Guid>();
        foreach (var node in document.Roots)
            ValidateNode(node, ids, 0);
    }

    private static void ValidateNode(PresetNode node, HashSet<Guid> ids, int depth)
    {
        if (node is null || depth > 20 || node.Id == Guid.Empty || !ids.Add(node.Id) || string.IsNullOrWhiteSpace(node.Name)
            || node.Name.Any(char.IsControl) || !Enum.IsDefined(node.Kind) || node.Children is null)
            throw new InvalidDataException("Invalid preset name, node type, nesting or duplicate ID.");
        if (node.Kind == NodeKind.Trigger)
        {
            if (node.Children.Length != 0 || node.Trigger is null)
                throw new InvalidDataException("A trigger requires a definition and cannot have children.");
            ValidateTrigger(node.Trigger);
            return;
        }

        if (node.Trigger is not null || (node.Kind == NodeKind.Theme && depth != 0))
            throw new InvalidDataException("Only top-level groups can be theme packs.");
        foreach (var child in node.Children)
            ValidateNode(child, ids, depth + 1);
    }

    public static void ValidateTrigger(Trigger trigger)
    {
        if (trigger.ActionId == 0 || (!Enum.IsDefined(trigger.Channel) || !Enum.IsDefined(trigger.Timing)) || string.IsNullOrWhiteSpace(trigger.Commands)
            || trigger.ActivationDelayMs < 0 || trigger.DeactivationDelayMs < 0)
            throw new InvalidDataException("Choose a skill and command channel, enter command lines and use nonnegative delays.");

        var lines = CommandLines(trigger.Commands);
        if (trigger.Channel == CommandChannel.NativeMacro && lines.Length > 15)
            throw new InvalidDataException("The native macro supports at most 15 lines.");
        foreach (var line in lines)
        {
            if (line.Any(char.IsControl) || (trigger.Channel == CommandChannel.NativeMacro && line.EnumerateRunes().Count() > 180))
                throw new InvalidDataException("Remove control characters and keep native macro lines within 180 characters.");
            if (trigger.Channel == CommandChannel.ChatEntry && System.Text.Encoding.UTF8.GetByteCount(line) > 500)
                throw new InvalidDataException("Chat input lines support at most 500 UTF-8 bytes.");
        }

        ValidateConditions(trigger.Conditions);
    }

    public static void ValidateConditions(Conditions conditions)
    {
        if (conditions is null || conditions.Values is null || conditions.PreciseTime is null
            || conditions.NearbyPlayers is null || conditions.Providers is null)
            throw new InvalidDataException("Invalid condition definition.");

        foreach (var (dimension, values) in conditions.Values)
        {
            if (!Enum.IsDefined(dimension) || dimension is Dimension.PreciseTime or Dimension.NearbyPlayer)
                throw new InvalidDataException("This condition needs its dedicated value format.");
            ValidateSelection(values);
            if (values.Include.Concat(values.Exclude).Any(value => !ValidValue(dimension, value)))
                throw new InvalidDataException($"Invalid value for {dimension}.");
        }

        if (conditions.PreciseTime.Any(range => range is null || range.StartMinute < 0
            || range.EndMinute > 1440 || range.StartMinute > range.EndMinute))
            throw new InvalidDataException("Eorzea time ranges must be ordered minutes within 0–1440.");

        if (conditions.NearbyPlayers.Any(player => player is null || string.IsNullOrWhiteSpace(player.Name)
            || player.Name.IndexOf('@') <= 0 || player.Name.IndexOf('@') != player.Name.LastIndexOf('@')
            || player.Name.EndsWith('@') || !float.IsFinite(player.Distance) || player.Distance < 0))
            throw new InvalidDataException("Nearby players require a Name@HomeWorld and a nonnegative distance.");

        foreach (var provider in conditions.Providers)
        {
            if (provider is null || string.IsNullOrWhiteSpace(provider.Plugin) || string.IsNullOrWhiteSpace(provider.Condition))
                throw new InvalidDataException("External conditions need a plugin ID and condition key.");
            ValidateSelection(provider.Values);
        }
    }

    private static void ValidateSelection(Selection values)
    {
        if (values is null || values.Include is null || values.Exclude is null
            || values.Include.Concat(values.Exclude).Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Choose valid include and exclude values.");
    }

    private static bool ValidValue(Dimension dimension, string value) => dimension switch
    {
        Dimension.State => Named<PlayerState>(value),
        Dimension.Time => Named<EorzeaPeriod>(value),
        Dimension.House => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var house)
            && Id(house) == value,
        Dimension.Gearset => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gearset)
            && gearset >= -1 && Id(gearset) == value,
        _ => uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Id(id) == value
    };

    private static bool Named<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, out var parsed) && Enum.IsDefined(parsed) && parsed.ToString() == value;

    public static string Id<T>(T value) where T : IFormattable => value.ToString(null, CultureInfo.InvariantCulture);

    public static CatalogEntry[] BuiltInValues(Dimension dimension) => dimension switch
    {
        Dimension.State => EnumEntries<PlayerState>(),
        Dimension.Time => EnumEntries<EorzeaPeriod>(),
        _ => []
    };

    private static CatalogEntry[] EnumEntries<T>() where T : struct, Enum =>
        Enum.GetNames<T>().Select(name => new CatalogEntry(name, name)).ToArray();

    public static string ProviderKey(string plugin, string condition) => plugin + "/" + condition;
}
