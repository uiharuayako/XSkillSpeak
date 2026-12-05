namespace XSkillSpeak.Core;

public sealed record ProviderState(FilterMode Mode, HashSet<string> CurrentItems);

public sealed record ConditionContext
{
    public Dictionary<Dimension, HashSet<string>> Values { get; init; } = [];
    public int? EorzeaMinute { get; init; }
    public Dictionary<string, float>? NearbyPlayers { get; init; }
    public Dictionary<string, ProviderState> Providers { get; init; } = [];

    public void Set<T>(Dimension dimension, T value) where T : IFormattable =>
        Values[dimension] = [PresetFormat.Id(value)];
}

public static class ConditionMatcher
{
    // DynamicBridge evaluates the coarse selection when either time switch is on.
    public static bool IsEnabled(Dimension dimension, Options options) =>
        !options.DisabledDimensions.Contains(dimension)
        || (dimension == Dimension.Time && !options.DisabledDimensions.Contains(Dimension.PreciseTime));
    public static EorzeaPeriod PeriodAt(int minute) => minute switch
    {
        < 300 => EorzeaPeriod.Night,
        < 420 => EorzeaPeriod.Dawn,
        < 720 => EorzeaPeriod.Morning,
        < 1020 => EorzeaPeriod.Day,
        < 1140 => EorzeaPeriod.Dusk,
        < 1320 => EorzeaPeriod.Evening,
        _ => EorzeaPeriod.Night
    };

    public static bool Matches(Conditions conditions, Options options, ConditionContext context)
    {
        foreach (var (dimension, selection) in conditions.Values)
        {
            if (!IsEnabled(dimension, options) || !Constrained(selection, options.AllowNegative)) continue;
            if (!context.Values.TryGetValue(dimension, out var available) || !MatchAny(selection, available, options.AllowNegative))
                return false;
        }

        if (IsEnabled(Dimension.PreciseTime, options)
            && !MatchAlternatives(conditions.PreciseTime, range => range.Exclude,
                range => context.EorzeaMinute >= range.StartMinute && context.EorzeaMinute <= range.EndMinute,
                context.EorzeaMinute.HasValue, options.AllowNegative))
            return false;

        if (IsEnabled(Dimension.NearbyPlayer, options)
            && !MatchAlternatives(conditions.NearbyPlayers, player => player.Exclude,
                player => context.NearbyPlayers!.TryGetValue(player.Name, out var distance)
                    && (player.Distance >= 150 || distance <= player.Distance),
                context.NearbyPlayers is not null, options.AllowNegative))
            return false;

        foreach (var filter in conditions.Providers)
        {
            var key = PresetFormat.ProviderKey(filter.Plugin, filter.Condition);
            if (options.DisabledProviderConditions.Contains(key) || !context.Providers.TryGetValue(key, out var provider))
                continue;
            var values = filter.Values;
            var matches = provider.Mode == FilterMode.Any
                ? MatchAny(values, provider.CurrentItems, options.AllowNegative)
                : values.Include.All(provider.CurrentItems.Contains)
                    && (!options.AllowNegative || values.Exclude.Length == 0
                        || !values.Exclude.All(provider.CurrentItems.Contains));
            if (!matches) return false;
        }

        return true;
    }

    private static bool Constrained(Selection selection, bool allowNegative) =>
        selection.Include.Length > 0 || (allowNegative && selection.Exclude.Length > 0);

    private static bool MatchAny(Selection selection, HashSet<string> actual, bool allowNegative) =>
        (selection.Include.Length == 0 || selection.Include.Any(actual.Contains))
            && (!allowNegative || !selection.Exclude.Any(actual.Contains));

    private static bool MatchAlternatives<T>(T[] items, Func<T, bool> excludes, Func<T, bool> matches,
        bool available, bool allowNegative)
    {
        var positive = items.Where(item => !excludes(item)).ToArray();
        var negative = allowNegative ? items.Where(excludes).ToArray() : [];
        if (positive.Length == 0 && negative.Length == 0) return true;
        return available && (positive.Length == 0 || positive.Any(matches)) && !negative.Any(matches);
    }
}

public sealed class ConditionWindows
{
    private sealed record Window(bool Matches, bool Active, long ChangedAt);
    private readonly Dictionary<Guid, Window> windows = [];

    public void Reset() => windows.Clear();

    public bool IsActive(Guid id, Trigger rule, bool matches, long nowMs)
    {
        if (rule.ActivationDelayMs == 0 && rule.DeactivationDelayMs == 0) return matches;
        var state = windows.GetValueOrDefault(id, new Window(false, false, nowMs));
        if (matches != state.Matches) state = state with { Matches = matches, ChangedAt = nowMs };
        var delay = state.Matches ? rule.ActivationDelayMs : rule.DeactivationDelayMs;
        if (nowMs - state.ChangedAt >= delay) state = state with { Active = matches };
        windows[id] = state;
        return state.Active;
    }
}
