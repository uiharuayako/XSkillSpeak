using System.Text.Json;
using XSkillSpeak;
using XSkillSpeak.Core;
using State = XSkillSpeak.Core.PlayerState;

var checks = 0;
void Require(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    checks++;
}

Trigger Confirmed(uint id) => new() { ActionId = id, Commands = "/echo confirmed" };
PresetNode Node(Trigger trigger) => new() { Name = "Test", Kind = NodeKind.Trigger, Trigger = trigger };
var basic = Confirmed(42);
var attempt = basic with { Timing = TriggerTiming.Attempted, Commands = "/echo attempted" };
var engine = new TriggerEngine();
var normal = new Options();
var context = new ConditionContext();
var rules = new[] { Node(basic), Node(attempt), Node(basic with { Commands = "/echo lower priority" }) };

Require(PresetStore.Parse<Trigger>("""{"actionId":42,"commands":"/echo legacy"}""").Timing == TriggerTiming.Confirmed,
    "Missing timing must default to confirmed.");
Require(ActionAttempts.Accept(1, 42, 0) && ActionAttempts.Accept(1, 42, 2), "Direct and Macro are initial requests.");
Require(!ActionAttempts.Accept(1, 42, 1) && !ActionAttempts.Accept(1, 42, 3)
    && !ActionAttempts.Accept(5, 42, 0) && !ActionAttempts.Accept(1, 0, 0), "Ignore queued/Combo, non-skill and zero ID.");
Require(engine.Select(rules, normal, 42, TriggerTiming.Attempted, context, 1).Single() == attempt,
    "Cooldown rejection can select the attempt rule with no confirmed event.");
Require(engine.Select(rules, normal, 42, TriggerTiming.Attempted, context, 2).Single() == attempt,
    "Two manual attempts must not debounce.");
Require(engine.Select(rules, normal, 42, TriggerTiming.Confirmed, context, 2).Single() == basic,
    "Server confirmation selects the confirmed rule regardless of attempt priority.");
Require(!engine.Select(rules, normal, 43, TriggerTiming.Attempted, context, 2).Any(), "Different action does not match.");
Require(engine.Select([Node(attempt with { Passthrough = true }), .. rules], normal, 42, TriggerTiming.Attempted, context, 2).Count() == 2,
    "Passthrough continues only within the selected timing.");

foreach (var channel in Enum.GetValues<CommandChannel>())
{
    var a = attempt with { Channel = channel, Commands = "/ac 43" };
    var b = attempt with { ActionId = 43, Channel = channel, Commands = "/ac 43" };
    var confirmB = Confirmed(43);
    var active = new[] { Node(a), Node(b), Node(confirmB) };
    var queue = new ActionEventQueue<(uint ActionId, TriggerTiming Timing)>();
    var dispatch = new ActionGeneratingSink((id, mode) =>
    {
        if (ActionAttempts.Accept(1, id, mode)) queue.Enqueue((id, TriggerTiming.Attempted));
    });
    int RunFrame(PresetNode[] enabled)
    {
        var count = 0;
        foreach (var entry in queue.ReadFrame())
        {
            foreach (var matched in engine.Select(enabled, normal, entry.ActionId, entry.Timing, context, 1))
            {
                CommandDispatch.Execute(matched, dispatch);
                count++;
            }
        }
        return count;
    }

    queue.Enqueue((42, TriggerTiming.Attempted));
    Require(RunFrame(active) == 1 && dispatch.Actions.SequenceEqual(new uint[] { 43 }), $"{channel}: A emits B in frame 1.");
    Require(RunFrame(active) == 1 && dispatch.Actions.Count == 2, $"{channel}: B emits itself in frame 2, including rejected requests.");
    Require(RunFrame(active) == 1 && dispatch.Actions.Count == 3, $"{channel}: self-chain still yields at each frame.");
    Require(RunFrame([active[0], active[2]]) == 0 && RunFrame(active) == 0, $"{channel}: disable B before the next frame.");
    queue.Enqueue((43, TriggerTiming.Confirmed));
    Require(RunFrame(active) == 1 && dispatch.Actions.Count == 3, $"{channel}: B's confirmed rule runs only with a separate confirmation.");
    queue.Enqueue((43, TriggerTiming.Attempted));
    queue.Clear();
    Require(RunFrame(active) == 0, $"{channel}: global disable clears pending events.");
}

var backlog = new ActionEventQueue<int>();
var events = Enumerable.Range(0, ActionEventQueue<int>.MaxPerFrame + 4).ToArray();
foreach (var value in events) backlog.Enqueue(value);
var firstFrame = backlog.ReadFrame().ToArray();
Require(firstFrame.Length == ActionEventQueue<int>.MaxPerFrame && firstFrame.SequenceEqual(events.Take(firstFrame.Length)),
    "Frame work is bounded and starts at the oldest pending event.");
Require(backlog.ReadFrame().SequenceEqual(events.Skip(firstFrame.Length)), "Later frames retain the remaining events in order.");

var filter = new ActionConfirmationFilter();
var confirmed = new ActionConfirmation(7, 1, 42, 21, 6000);
Require(!filter.Accept(confirmed with { CasterId = 8 }, 7) && !filter.Accept(confirmed with { SourceSequence = 0 }, 7)
    && !filter.Accept(confirmed with { ActionType = 2 }, 7), "Reject remote, autonomous and non-skill effects.");
Require(filter.Accept(confirmed, 7) && !filter.Accept(confirmed, 7), "One confirmation with repeated/multi-target packets.");
Require(filter.Accept(confirmed with { GlobalSequence = 6001, SourceSequence = 22 }, 7), "Separate action remains eligible.");

var sink = new RecordingSink();
var macro = basic with { Commands = "/echo  你好 <t>\r\n/wait 2\n/echo second" };
CommandDispatch.Execute(macro, sink);
Require(sink.Macros.Single().SequenceEqual(new[] { "/echo  你好 <t>", "/wait 2", "/echo second" })
    && sink.Chat.Count == 0, "Native dispatch preserves literals, order, placeholders and waits.");
CommandDispatch.Execute(macro with { Channel = CommandChannel.ChatEntry }, sink);
Require(sink.Chat.SequenceEqual(sink.Macros.Single()) && sink.Macros.Count == 1, "Chat entry receives each line exactly once.");
try
{
    PresetFormat.ValidateTrigger(macro with { Commands = string.Join("\n", Enumerable.Repeat("/echo line", 16)) });
    throw new Exception("Invalid macro was accepted.");
}
catch (InvalidDataException) { checks++; }

var windows = new ConditionWindows();
var windowId = Guid.NewGuid();
var timed = basic with { ActivationDelayMs = 100, DeactivationDelayMs = 150 };
Require(!windows.IsActive(windowId, timed, true, 0) && !windows.IsActive(windowId, timed, true, 99)
    && windows.IsActive(windowId, timed, true, 100), "Activation starts when conditions are first true.");
Require(windows.IsActive(windowId, timed, false, 120) && windows.IsActive(windowId, timed, false, 269)
    && !windows.IsActive(windowId, timed, false, 270), "Deactivation preserves eligibility until delay expires.");

var ordinary = new Dictionary<Dimension, Selection>
{
    [Dimension.State] = new(["InCombat"], ["Dead"]),
    [Dimension.Weather] = new(["3"], []), [Dimension.Territory] = new(["131"], []),
    [Dimension.Map] = new(["14", "16"], ["16"]), [Dimension.House] = new(["18446744073709550000"], []),
    [Dimension.Emote] = new(["88"], []), [Dimension.Job] = new(["19"], []),
    [Dimension.Time] = new(["Dawn"], []), [Dimension.World] = new(["75"], []),
    [Dimension.Gearset] = new(["0"], []), [Dimension.OnlineStatus] = new(["1"], []),
    [Dimension.Mount] = new(["0"], [])
};
var criteria = new Conditions
{
    Values = ordinary,
    PreciseTime = [new(300, 301), new(301, 301, true)],
    NearbyPlayers = [new("Example Person@Example", 20), new("Unwelcome Person@Example", 150, true)]
};
var nearby = new Dictionary<string, float> { ["Example Person@Example"] = 20 };
var game = new ConditionContext
{
    Values = ordinary.ToDictionary(entry => entry.Key, entry => new HashSet<string>([entry.Value.Include[0]])),
    EorzeaMinute = 300, NearbyPlayers = nearby
};
Require(ConditionMatcher.Matches(criteria, normal, game), "Fourteen dimensions match jointly with inclusive boundaries.");
game.Values[Dimension.Map] = ["16"];
Require(!ConditionMatcher.Matches(criteria, normal, game) && ConditionMatcher.Matches(criteria, normal with { AllowNegative = false }, game),
    "Two maps in one territory are distinct; a negative veto wins over a positive.");
Require(ConditionMatcher.Matches(criteria, normal with { DisabledDimensions = [Dimension.Map] }, game), "Dimension switches are effective.");
game.Values[Dimension.Map] = ["14"];
Require(!ConditionMatcher.Matches(criteria, normal, game with { EorzeaMinute = 301 }), "An inclusive negative time range vetoes.");
nearby["Example Person@Example"] = 20.01f;
Require(!ConditionMatcher.Matches(criteria, normal, game), "Nearby distance excludes a player beyond the cutoff.");
nearby["Example Person@Example"] = 19;
nearby["Unwelcome Person@Example"] = 170;
Require(!ConditionMatcher.Matches(criteria, normal, game), "A configured radius ≥150 matches any loaded player.");
Require(new[] { 299, 300, 420, 720, 1020, 1140, 1320 }.Select(ConditionMatcher.PeriodAt).SequenceEqual(
    new[] { EorzeaPeriod.Night, EorzeaPeriod.Dawn, EorzeaPeriod.Morning, EorzeaPeriod.Day,
        EorzeaPeriod.Dusk, EorzeaPeriod.Evening, EorzeaPeriod.Night }), "Coarse ET boundaries.");

var halfPastSix = new ConditionContext { EorzeaMinute = 390, Values = { [Dimension.Time] = ["Dawn"] } };
var dayWithInterval = new Conditions
{
    Values = { [Dimension.Time] = new(["Day"], []) },
    PreciseTime = [new(360, 1080)]
};
var mixed = normal with { DisabledDimensions = [Dimension.Time] };
Require(ConditionMatcher.IsEnabled(Dimension.Time, mixed) && !ConditionMatcher.Matches(dayWithInterval, mixed, halfPastSix),
    "Precise enabled + coarse disabled still applies the coarse selection.");
Require(!ConditionMatcher.Matches(dayWithInterval, normal with { DisabledDimensions = [Dimension.PreciseTime] }, halfPastSix),
    "Coarse-only applies its selection without precise conditions.");
Require(ConditionMatcher.Matches(dayWithInterval with { Values = [] }, mixed, halfPastSix),
    "Precise time without a coarse selection still accepts an included minute.");
Require(ConditionMatcher.Matches(dayWithInterval, normal with { DisabledDimensions = [Dimension.Time, Dimension.PreciseTime] },
    halfPastSix with { EorzeaMinute = 90 }), "Disabling both time switches ignores both selections.");

var initial = new CharacterFacts(false, false, false, false, false, false, false, false, false, false, false);
var observed = new[] { initial with { Swimming = true }, initial with { Swimming = true, Moving = true },
    initial with { Diving = true }, initial with { Mounted = true }, initial with { Mounted = true, Flying = true },
    initial with { Mounted = true, Diving = true }, initial with { InWater = true },
    initial with { WatchingCutscene = true, InCombat = true, Dead = true, Crafting = true, WeaponDrawn = true } };
Require(observed.SelectMany(CharacterStates.Match).ToHashSet().SetEquals(Enum.GetNames<State>()), "All twelve states have matching facts.");
Require(CharacterStates.Match(initial with { Diving = true, Swimming = true, InWater = true }).Contains("WadingInWater") == false,
    "Swimming/diving are not wading.");

var any = new ExtraConditionFilterAny();
var all = new ExtraConditionFilterAll();
var manager = new TestManager { conditions = { ["test"] = new() { ["any"] = any, ["all"] = all } } };
var external = new Conditions
{
    Providers = [new("test", "any", new(["a", "b"], ["ban"])), new("test", "all", new(["x", "y"], ["u", "v"]))]
};
ConditionContext ProviderContext() => new() { Providers = BridgeProviders.FromManager(manager, true).Values };
any.currentItems.UnionWith(["b"]);
all.currentItems.UnionWith(["x", "y", "v"]);
Require(BridgeProviders.FromManager(manager, true).Catalog.Length == 2 && ConditionMatcher.Matches(external, normal, ProviderContext()),
    "Actual provider adapter reads labels, items, and any/all matching.");
any.currentItems.Add("ban");
Require(!ConditionMatcher.Matches(external, normal, ProviderContext()), "Any excludes any negative item.");
any.currentItems.Remove("ban");
all.currentItems.Add("u");
Require(!ConditionMatcher.Matches(external, normal, ProviderContext()), "All vetoes when all negative items are present.");
Require(ConditionMatcher.Matches(external, normal with { DisabledProviderConditions = ["test/all"] }, ProviderContext()),
    "Disabled provider condition is skipped.");
manager.conditions.Clear();
Require(ConditionMatcher.Matches(external, normal, ProviderContext()) && BridgeProviders.Read(false, true).Status == "NotLoaded",
    "Unavailable provider follows upstream skip semantics and is surfaced separately.");

var folder = Directory.CreateTempSubdirectory("xskillspeak-check-");
try
{
    var store = new PresetStore(Path.Combine(folder.FullName, "presets.json"));
    var other = new PresetStore(store.Path);
    var pack = new PresetNode { Kind = NodeKind.Theme, Name = "主题", Enabled = false };
    var inner = new PresetNode { Name = "职业" };
    var sub = new PresetNode { Name = "技能" };
    var first = Node(attempt with { Conditions = criteria, Commands = "/echo  你好\n/echo 世界 " });
    var second = Node(Confirmed(44) with { Conditions = new() { Values = { [Dimension.Job] = new(["24"], []) } } });
    var saved = store.Update(doc => PresetTree.Add(doc, null, pack));
    saved = other.Update(doc => PresetTree.Add(doc, pack.Id, inner), saved.Revision);
    saved = store.Update(doc => PresetTree.Add(doc, inner.Id, sub), saved.Revision);
    saved = other.Update(doc => PresetTree.Add(PresetTree.Add(doc, sub.Id, first), sub.Id, second), saved.Revision);
    Require(!PresetTree.Traverse(saved.Roots, true).Any(), "Disabled ancestor suppresses both jobs.");
    var previousRevision = saved.Revision;
    saved = other.Update(doc => PresetTree.Edit(doc, pack.Id, node => node with { Enabled = true }));
    Require(PresetTree.Traverse(saved.Roots, true).Count() == 5, "Enabling a pack exposes its ordered children.");
    try
    {
        store.Update(doc => doc with { Roots = [] }, previousRevision);
        throw new Exception("Stale editor overwrote MCP revision.");
    }
    catch (InvalidOperationException) { checks++; }
    saved = store.Update(doc => PresetTree.Move(doc, second.Id, inner.Id), saved.Revision);
    var exported = PresetStore.Serialize(PresetTree.Require(saved, sub.Id));
    var imported = PresetTree.WithNewIds(PresetStore.Parse<PresetNode>(exported));
    saved = store.Update(doc => PresetTree.Add(doc, inner.Id, imported), saved.Revision);
    Require(PresetTree.Require(saved, inner.Id).Children.Length == 3, "Import preserves sibling rule and group.");
    var restored = PresetTree.Require(other.Read(), imported.Id).Children.Single().Trigger!;
    Require(restored.Timing == TriggerTiming.Attempted && restored.Commands == first.Trigger!.Commands
        && restored.Conditions.Values[Dimension.Map].Exclude.Single() == "16", "Round trip preserves timing, multiline Chinese and conditions.");
    try
    {
        store.Update(doc => PresetTree.Add(doc, null, imported));
        throw new Exception("Duplicate ID was not rejected.");
    }
    catch (InvalidDataException) { checks++; }
    Require(other.Read().Revision == saved.Revision, "Failed import leaves saved revision and tree unchanged.");
    try
    {
        PresetStore.Parse<Trigger>("""{"actionId":42,"commands":"/echo legacy","timing":"automatic"}""");
        throw new Exception("Unknown timing was not rejected.");
    }
    catch (JsonException) { checks++; }
}
finally
{
    foreach (var file in folder.EnumerateFiles()) file.Delete();
    folder.Delete();
}
Console.WriteLine($"{checks} fixture assertions passed.");

sealed class RecordingSink : ICommandSink
{
    public List<string[]> Macros { get; } = [];
    public List<string> Chat { get; } = [];
    public void RunMacro(string[] lines) => Macros.Add(lines);
    public void EnterChat(string line) => Chat.Add(line);
}

sealed class ActionGeneratingSink(Action<uint, byte> onAction) : ICommandSink
{
    public List<uint> Actions { get; } = [];
    public void RunMacro(string[] lines)
    {
        foreach (var line in lines) Submit(line, 2);
    }
    public void EnterChat(string line) => Submit(line, 0);

    private void Submit(string line, byte mode)
    {
        const string command = "/ac ";
        if (!line.StartsWith(command, StringComparison.Ordinal) || !uint.TryParse(line.AsSpan(command.Length), out var id)) return;
        Actions.Add(id);
        onAction(id, mode);
    }
}

sealed class TestManager
{
    public Dictionary<string, Dictionary<string, object>> conditions = [];
}

sealed class ExtraConditionFilterAny
{
    public string label = "Any fixture";
    public List<(string, string)> allItems = [("b", "Bee")];
    public HashSet<string> currentItems = [];
}

sealed class ExtraConditionFilterAll
{
    public string label = "All fixture";
    public List<(string, string)> allItems = [("x", "Ex"), ("y", "Why")];
    public HashSet<string> currentItems = [];
}
