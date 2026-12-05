using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using XSkillSpeak.Core;

namespace XSkillSpeak;

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly ICommandManager commands;
    private readonly IPluginLog log;
    private readonly IDataManager data;
    private readonly PresetStore store;
    private readonly GameConditions gameConditions;
    private readonly NativeCommands nativeCommands = new();
    private readonly NativeActions? nativeActions;
    private readonly ActionConfirmationFilter confirmations = new();
    private readonly TriggerEngine engine = new();
    private readonly SettingsWindow settings;
    private PresetNode[] rules = [];
    private PresetNode[] timedRules = [];
    private HashSet<Dimension> timedDimensions = [];
    private bool timedProviders;
    private bool documentFailed;
    private bool hasReadDocument;
    private bool previouslyLoggedIn;
    private long nextRead;
    private (DateTime LastWrite, DateTime Creation, long Length)? readStamp;
    private long nextSample;
    private long nextProviders;
    private string? savedProviderCatalog;
    private string hookError = "";

    internal PresetDocument Document { get; private set; } = new();
    internal GameCatalog Catalog { get; private set; } = new("", [], [], []);
    internal string Status { get; private set; } = "";
    internal string ProviderStatus { get; private set; } = "NotLoaded";
    internal string ConfigPath => store.Path;
    internal uint TerritoryId => client.IsLoggedIn ? client.TerritoryType : 0;
    internal uint MapId => client.IsLoggedIn ? client.MapId : 0;
    internal ulong IndoorHouseId => client.IsLoggedIn && player.IsLoaded ? GameConditions.CurrentIndoorHouseId() : 0;
    internal bool CanRun => nativeActions is not null && Document.Options.Enabled && !documentFailed;

    public Plugin(IDalamudPluginInterface pluginInterface, IFramework framework, IClientState client,
        IPlayerState player, IObjectTable objects, ICondition condition, IGameInteropProvider interop,
        ICommandManager commands, IDataManager data, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.framework = framework;
        this.client = client;
        this.player = player;
        this.commands = commands;
        this.log = log;
        this.data = data;
        store = new PresetStore(Path.Combine(pluginInterface.GetPluginConfigDirectory(), "presets.json"));
        gameConditions = new(client, player, objects, condition);
        try { nativeActions = new(interop); }
        catch (Exception error)
        {
            hookError = error.Message;
            log.Error(error, "XSkillSpeak could not subscribe to confirmed actions.");
        }

        settings = new(this, pluginInterface.UiLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            || client.ClientLanguage.ToString().StartsWith("Chinese", StringComparison.Ordinal));
        ReadDocument();
        pluginInterface.UiBuilder.Draw += settings.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += settings.Open;
        pluginInterface.UiBuilder.OpenMainUi += settings.Open;
        commands.AddHandler("/xskillspeak", new CommandInfo((_, _) => settings.Open())
        {
            HelpMessage = "Open skill-triggered commands and theme packs."
        });
        framework.Update += Update;
    }

    internal void Edit(Func<PresetDocument, PresetDocument> edit, long revision)
    {
        try
        {
            SetDocument(store.Update(edit, revision));
            readStamp = null;
        }
        catch
        {
            ReadDocument();
            throw;
        }
    }

    private void ReadDocument()
    {
        try
        {
            var file = new FileInfo(store.Path);
            var stamp = file.Exists ? (file.LastWriteTimeUtc, file.CreationTimeUtc, file.Length) : default;
            if (readStamp == stamp) return;
            var loaded = store.Read();
            readStamp = stamp;
            if (!hasReadDocument || documentFailed || loaded.Revision != Document.Revision)
                SetDocument(loaded);
            hasReadDocument = true;
            documentFailed = false;
            if (Status.StartsWith("Preset file: ", StringComparison.Ordinal)) Status = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            if (!documentFailed) log.Error(error, "XSkillSpeak could not read the preset file.");
            documentFailed = true;
            Status = "Preset file: " + error.Message;
        }
    }

    private void SetDocument(PresetDocument document)
    {
        Document = document;
        rules = PresetTree.Traverse(document.Roots, activeOnly: true).Where(node => node.Trigger is not null).ToArray();
        if (nativeActions is not null)
        {
            nativeActions.CaptureAttempts = document.Options.Enabled
                && rules.Any(node => node.Trigger!.Timing == TriggerTiming.Attempted);
            if (!document.Options.Enabled) nativeActions.Clear();
        }
        timedRules = rules.Where(node => node.Trigger!.ActivationDelayMs > 0 || node.Trigger.DeactivationDelayMs > 0).ToArray();
        timedDimensions = Needed(timedRules);
        timedProviders = UsesProvider(timedRules);
        engine.Reset();
        nextSample = 0;
    }

    private void Update(IFramework _)
    {
        try { Tick(Environment.TickCount64); }
        catch (Exception error)
        {
            var message = error.Message;
            if (Status != message) log.Error(error, "XSkillSpeak framework update failed.");
            Status = message;
        }
    }

    private void Tick(long now)
    {
        if (now >= nextRead)
        {
            nextRead = now + 400;
            ReadDocument();
        }

        if (now >= nextProviders)
        {
            nextProviders = now + 2000;
            RefreshCatalog();
        }

        var loggedIn = client.IsLoggedIn && player.IsLoaded && !client.IsGPosing;
        if (!loggedIn || !CanRun)
        {
            if (previouslyLoggedIn)
            {
                engine.Reset();
                confirmations.Reset();
            }
            nativeActions?.Clear();
            previouslyLoggedIn = false;
            return;
        }

        previouslyLoggedIn = true;
        if (now >= nextSample && timedRules.Length > 0)
        {
            nextSample = now + 100;
            engine.Sample(timedRules, Document.Options, ConditionSnapshot(timedDimensions, timedProviders), now);
        }

        foreach (var action in nativeActions!.ReadFrame())
        {
            if (action.Timing == TriggerTiming.Confirmed && !confirmations.Accept(action.Confirmation, player.EntityId)) continue;
            var candidates = rules.Where(node => node.Trigger!.ActionId == action.ActionId && node.Trigger.Timing == action.Timing).ToArray();
            if (candidates.Length == 0) continue;
            var context = ConditionSnapshot(Needed(candidates), UsesProvider(candidates));
            foreach (var rule in engine.Select(candidates, Document.Options, action.ActionId, action.Timing, context, now))
            {
                try
                {
                    CommandDispatch.Execute(rule, nativeCommands);
                    Status = "";
                }
                catch (InvalidOperationException error)
                {
                    Status = error.Message;
                    log.Warning(error, "XSkillSpeak could not submit action {ActionId}.", action.ActionId);
                }
            }
        }
    }

    private ConditionContext ConditionSnapshot(HashSet<Dimension> dimensions, bool useProviders)
    {
        var values = useProviders ? ReadProviders(includeCatalog: false).Values : [];
        return gameConditions.Capture(Document.Options, dimensions, values);
    }

    private ProviderSnapshot ReadProviders(bool includeCatalog)
    {
        var loaded = pluginInterface.InstalledPlugins.Any(plugin =>
            plugin.IsLoaded && plugin.InternalName == "DynamicBridge");
        var snapshot = BridgeProviders.Read(loaded, includeCatalog);
        ProviderStatus = snapshot.Status;
        return snapshot;
    }

    private void RefreshCatalog()
    {
        if (Catalog.Language != data.Language.ToString()) Catalog = CatalogBuilder.Build(data);
        var extra = ReadProviders(includeCatalog: true).Catalog;
        var key = Catalog.Language + PresetStore.Serialize(extra);
        if (key == savedProviderCatalog) return;
        Catalog = Catalog with { Providers = extra };
        store.WriteCatalog(Catalog);
        savedProviderCatalog = key;
    }

    private HashSet<Dimension> Needed(IEnumerable<PresetNode> selected)
    {
        HashSet<Dimension> required = [];
        foreach (var node in selected)
        {
            var conditions = node.Trigger!.Conditions;
            required.UnionWith(conditions.Values.Keys);
            if (conditions.PreciseTime.Length > 0) required.Add(Dimension.PreciseTime);
            if (conditions.NearbyPlayers.Length > 0) required.Add(Dimension.NearbyPlayer);
        }
        required.RemoveWhere(dimension => !ConditionMatcher.IsEnabled(dimension, Document.Options));
        return required;
    }

    private static bool UsesProvider(IEnumerable<PresetNode> selected) =>
        selected.Any(node => node.Trigger!.Conditions.Providers.Length > 0);

    internal string HookError => hookError;

    public void Dispose()
    {
        framework.Update -= Update;
        commands.RemoveHandler("/xskillspeak");
        pluginInterface.UiBuilder.Draw -= settings.Draw;
        pluginInterface.UiBuilder.OpenConfigUi -= settings.Open;
        pluginInterface.UiBuilder.OpenMainUi -= settings.Open;
        nativeActions?.Dispose();
    }
}
