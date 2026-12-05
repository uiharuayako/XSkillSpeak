namespace XSkillSpeak.Core;

public readonly record struct ActionConfirmation(uint CasterId, byte ActionType, uint ActionId,
    ushort SourceSequence, uint GlobalSequence);

public static class ActionAttempts
{
    public static bool Accept(byte actionType, uint actionId, byte mode) =>
        actionType == 1 && actionId != 0 && mode is 0 or 2;
}

public sealed class ActionConfirmationFilter
{
    private const int RecentCapacity = 128;
    private readonly HashSet<(uint Global, ushort Source, uint Action)> seen = [];
    private readonly Queue<(uint Global, ushort Source, uint Action)> recent = [];
    private uint previousPlayer;

    public void Reset()
    {
        previousPlayer = 0;
        seen.Clear();
        recent.Clear();
    }

    public bool Accept(ActionConfirmation confirmation, uint playerEntityId)
    {
        if (previousPlayer != playerEntityId)
        {
            Reset();
            previousPlayer = playerEntityId;
        }

        if (playerEntityId == 0 || confirmation.CasterId != playerEntityId || confirmation.ActionType != 1
            || confirmation.ActionId == 0 || confirmation.SourceSequence == 0)
            return false;

        var identity = (confirmation.GlobalSequence, confirmation.SourceSequence, confirmation.ActionId);
        if (!seen.Add(identity)) return false;
        recent.Enqueue(identity);
        if (recent.Count > RecentCapacity) seen.Remove(recent.Dequeue());
        return true;
    }
}

public sealed class TriggerEngine
{
    private readonly ConditionWindows windows = new();
    public void Reset() => windows.Reset();

    public void Sample(IEnumerable<PresetNode> rules, Options options, ConditionContext context, long nowMs)
    {
        foreach (var node in rules)
        {
            var rule = node.Trigger!;
            if (rule.ActivationDelayMs > 0 || rule.DeactivationDelayMs > 0)
                windows.IsActive(node.Id, rule, ConditionMatcher.Matches(rule.Conditions, options, context), nowMs);
        }
    }

    public IEnumerable<Trigger> Select(IEnumerable<PresetNode> rules, Options options, uint actionId, TriggerTiming timing,
        ConditionContext context, long nowMs)
    {
        foreach (var node in rules)
        {
            var rule = node.Trigger!;
            if (rule.ActionId != actionId || rule.Timing != timing
                || !windows.IsActive(node.Id, rule, ConditionMatcher.Matches(rule.Conditions, options, context), nowMs))
                continue;

            yield return rule;
            if (!rule.Passthrough) yield break;
        }
    }
}

public interface ICommandSink
{
    void RunMacro(string[] lines);
    void EnterChat(string line);
}

public static class CommandDispatch
{
    public static void Execute(Trigger rule, ICommandSink sink)
    {
        var lines = PresetFormat.CommandLines(rule.Commands);
        if (rule.Channel == CommandChannel.NativeMacro)
        {
            sink.RunMacro(lines);
            return;
        }

        foreach (var line in lines)
            if (!string.IsNullOrWhiteSpace(line))
                sink.EnterChat(line);
    }
}

