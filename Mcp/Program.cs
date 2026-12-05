using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using XSkillSpeak.Core;

if (args is not ["--presets", var path])
{
    Console.Error.WriteLine("Usage: XSkillSpeak.Mcp --presets <path to presets.json>");
    return 2;
}

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders().AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton(new PresetStore(path));
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<PresetTools>(PresetFormat.Json)
    .WithRequestFilters(filters => filters.AddCallToolFilter(PresetCallErrors.Filter));
await builder.Build().RunAsync();
return 0;

[McpServerToolType]
internal sealed class PresetTools(PresetStore store)
{
    [McpServerTool(Name = "list_presets", ReadOnly = true)]
    [Description("List current preset groups, theme packs and trigger definitions. A group ID selects the destination of subsequent edits.")]
    public PresetDocument ListPresets([Description("Optional ID of one group or trigger to inspect.")] Guid? id = null)
    {
        var document = store.Read();
        return id.HasValue ? document with { Roots = [PresetTree.Require(document, id.Value)] } : document;
    }

    [McpServerTool(Name = "find_skills", ReadOnly = true)]
    [Description("Find game-localized skill names and stable action row IDs by name, ID, and optionally numeric job ID. Open the Dalamud plugin once to populate the local catalog.")]
    public object FindSkills(string query = "", string? jobId = null, int limit = 25)
    {
        var catalog = store.ReadCatalog();
        return new
        {
            catalogAvailable = catalog is not null,
            language = catalog?.Language,
            skills = catalog?.Skills.Where(row => Match(row.Name, PresetFormat.Id(row.Id), query)
                    && (jobId is null || row.Jobs.Contains(jobId)))
                .Take(Math.Clamp(limit, 1, 100)).ToArray() ?? []
        };
    }

    [McpServerTool(Name = "find_conditions", ReadOnly = true)]
    [Description("Discover condition formats and supported dimensions. Provide a dimension to search its localized game values by name or ID. map refers to the actual Map sheet row (map or floor) and territory to the TerritoryType row.")]
    public object FindConditions(Dimension? dimension = null, string query = "", int limit = 25)
    {
        var catalog = store.ReadCatalog();
        var values = dimension is Dimension selected
            ? catalog?.Values.GetValueOrDefault(selected) ?? PresetFormat.BuiltInValues(selected)
            : [];
        return new
        {
            catalogAvailable = catalog is not null,
            language = catalog?.Language,
            dimensions = Enum.GetValues<Dimension>(),
            values = values.Where(row => Match(row.Name, row.Value, query)).Take(Math.Clamp(limit, 1, 100)).ToArray(),
            providers = catalog?.Providers ?? [],
            selectionFormat = "Values are string IDs. Use include and exclude arrays. State and time use the returned enum names.",
            triggerTimings = new { confirmed = "Default. Locally used action reported by the server.", attempted = "Action input even if rejected by cooldown. Automatic queue retries are excluded." },
            preciseTimeFormat = "{ startMinute: 0, endMinute: 1440, exclude: false } (inclusive Eorzea minutes).",
            nearbyPlayerFormat = "{ name: 'Character Name@HomeWorld', distance: 20, exclude: false } (yalms, 150 for any loaded match).",
            providerFormat = "{ plugin: 'plugin ID', condition: 'key', values: { include: [], exclude: [] } }.",
            unlistedNumericValues = new { house = "unsigned 64-bit indoor house ID", gearset = "zero-based gearset index" }
        };
    }

    [McpServerTool(Name = "create_group")]
    [Description("Create a nested group or a top-level theme pack and return its ID for subsequent edits.")]
    public object CreateGroup(string name, Guid? parentId = null, bool theme = false, bool enabled = true,
        long? expectedRevision = null)
    {
        var node = new PresetNode { Name = name, Kind = theme ? NodeKind.Theme : NodeKind.Group, Enabled = enabled };
        var updated = store.Update(document => PresetTree.Add(document, parentId, node), expectedRevision);
        return new { id = node.Id, revision = updated.Revision, parentId };
    }

    [McpServerTool(Name = "save_trigger")]
    [Description("Create a trigger in a group (use parentId), or replace a trigger's settings by triggerId. For an existing trigger, omit parentId to retain its location. Save only, without executing commands.")]
    public object SaveTrigger(string name, uint actionId, CommandChannel channel, string commands,
        Conditions? conditions = null, Guid? parentId = null, Guid? triggerId = null, bool? enabled = null,
        bool? passthrough = null, int? activationDelayMs = null, int? deactivationDelayMs = null,
        TriggerTiming? timing = null, long? expectedRevision = null)
    {
        var node = new PresetNode
        {
            Id = triggerId ?? Guid.NewGuid(), Kind = NodeKind.Trigger, Name = name, Enabled = enabled ?? false,
            Trigger = new Trigger
            {
                ActionId = actionId, Timing = timing ?? TriggerTiming.Confirmed, Channel = channel, Commands = commands, Conditions = conditions ?? new(),
                Passthrough = passthrough ?? false, ActivationDelayMs = activationDelayMs ?? 0, DeactivationDelayMs = deactivationDelayMs ?? 0
            }
        };
        var updated = store.Update(document =>
        {
            if (!triggerId.HasValue) return PresetTree.Add(document, parentId, node);
            var edited = PresetTree.Edit(document, node.Id, existing => existing.Kind == NodeKind.Trigger
                ? node with
                {
                    Enabled = enabled ?? existing.Enabled,
                    Trigger = node.Trigger! with
                    {
                        Timing = timing ?? existing.Trigger!.Timing,
                        Conditions = conditions ?? existing.Trigger!.Conditions,
                        Passthrough = passthrough ?? existing.Trigger!.Passthrough,
                        ActivationDelayMs = activationDelayMs ?? existing.Trigger!.ActivationDelayMs,
                        DeactivationDelayMs = deactivationDelayMs ?? existing.Trigger!.DeactivationDelayMs
                    }
                }
                : throw new InvalidDataException("The selected preset is a group, not a trigger."));
            return parentId.HasValue ? PresetTree.Move(edited, node.Id, parentId) : edited;
        }, expectedRevision);
        return new { id = node.Id, revision = updated.Revision, parentId };
    }

    [McpServerTool(Name = "configure_preset")]
    [Description("Rename, enable, disable, or move an existing trigger, group, or theme by ID. Enabling or disabling a theme controls all of its descendants.")]
    public object ConfigurePreset(Guid id, string? name = null, bool? enabled = null, Guid? parentId = null,
        bool moveToRoot = false, long? expectedRevision = null)
    {
        if (parentId.HasValue && moveToRoot) throw new ArgumentException("Choose either parentId or moveToRoot.", nameof(moveToRoot));
        var updated = store.Update(document =>
        {
            var edited = PresetTree.Edit(document, id, node => node with
            {
                Name = name ?? node.Name, Enabled = enabled ?? node.Enabled
            });
            return parentId.HasValue || moveToRoot ? PresetTree.Move(edited, id, parentId) : edited;
        }, expectedRevision);
        return new { id, revision = updated.Revision };
    }

    private static bool Match(string name, string value, string query) =>
        name.Contains(query, StringComparison.OrdinalIgnoreCase) || value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
