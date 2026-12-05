using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using XSkillSpeak.Core;
using State = XSkillSpeak.Core.PlayerState;

namespace XSkillSpeak;

internal sealed unsafe class GameConditions(IClientState client, IPlayerState player, IObjectTable objects, ICondition flags)
{
    // The API 15 MoveController exposes no named wading field. The pinned ECommons
    // CharacterFunctions.IsInWater contract reads this player-relative byte.
    private const int WadingFlagOffset = 1452;

    public ConditionContext Capture(Options options, HashSet<Dimension> needed,
        Dictionary<string, ProviderState> providers)
    {
        var local = objects.LocalPlayer;
        var context = new ConditionContext { Providers = providers };
        if (local is null || !player.IsLoaded) return context;

        if (needed.Contains(Dimension.Territory)) context.Set(Dimension.Territory, client.TerritoryType);
        if (needed.Contains(Dimension.Map)) context.Set(Dimension.Map, client.MapId);
        if (needed.Contains(Dimension.World)) context.Set(Dimension.World, player.CurrentWorld.RowId);
        if (needed.Contains(Dimension.Job))
        {
            var job = player.ClassJob.RowId;
            context.Set(Dimension.Job, options.UnifyJobs ? UpgradedJob(job) : job);
        }

        if (needed.Contains(Dimension.Weather) && WeatherManager.Instance() is var weather && weather is not null)
            context.Set(Dimension.Weather, weather->WeatherId);
        if (needed.Contains(Dimension.House)) context.Set(Dimension.House, CurrentIndoorHouseId());
        if (needed.Contains(Dimension.Gearset) && RaptureGearsetModule.Instance() is var gearset && gearset is not null)
            context.Set(Dimension.Gearset, gearset->CurrentGearsetIndex);

        var character = (Character*)local.Address;
        if (character is not null)
        {
            if (needed.Contains(Dimension.Emote)) context.Set(Dimension.Emote, NormalizeEmote(character->EmoteController.EmoteId));
            if (needed.Contains(Dimension.OnlineStatus)) context.Set(Dimension.OnlineStatus, character->OnlineStatus);
            if (needed.Contains(Dimension.Mount)) context.Set(Dimension.Mount, character->Mount.MountId);
            if (needed.Contains(Dimension.State))
                context.Values[Dimension.State] = States(character, local.IsDead);
        }

        if ((needed.Contains(Dimension.Time) || needed.Contains(Dimension.PreciseTime))
            && Framework.Instance() is var framework && framework is not null)
        {
            var seconds = framework->ClientTime.EorzeaTime;
            var minute = (int)((seconds % 86400 + 86400) % 86400 / 60);
            context = context with { EorzeaMinute = minute };
            context.Values[Dimension.Time] = [ConditionMatcher.PeriodAt(minute).ToString()];
        }

        if (needed.Contains(Dimension.NearbyPlayer))
        {
            Dictionary<string, float> nearby = new(StringComparer.Ordinal);
            foreach (var other in objects.OfType<Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter>())
            {
                if (other.GameObjectId == local.GameObjectId || other.ObjectIndex >= 240 || !other.IsValid()) continue;
                if (other.HomeWorld.ValueNullable is not { } world) continue;
                var name = other.Name.TextValue + "@" + world.Name.ExtractText();
                var distance = Vector3.Distance(local.Position, other.Position);
                if (!nearby.TryGetValue(name, out var current) || current > distance) nearby[name] = distance;
            }
            context = context with { NearbyPlayers = nearby };
        }

        return context;
    }

    internal static ulong CurrentIndoorHouseId()
    {
        var housing = HousingManager.Instance();
        if (housing is null || !housing->IsInside()) return 0;
        var id = housing->GetCurrentIndoorHouseId().Id;
        return id == ulong.MaxValue ? 0 : id;
    }

    private HashSet<string> States(Character* character, bool dead)
    {
        var moving = AgentMap.Instance();
        return CharacterStates.Match(new CharacterFacts(
            flags[ConditionFlag.Swimming], moving is not null && moving->IsPlayerMoving,
            flags[ConditionFlag.Diving], flags[ConditionFlag.Mounted], flags[ConditionFlag.InFlight],
            *((byte*)character + WadingFlagOffset) == 1,
            flags[ConditionFlag.OccupiedInCutSceneEvent] || flags[ConditionFlag.WatchingCutscene78],
            flags[ConditionFlag.InCombat], dead, flags[ConditionFlag.Crafting], character->IsWeaponDrawn));
    }

    private static uint NormalizeEmote(ushort id) => id is 88 or 89 or 99 or 100 ? 88u : id;

    private static uint UpgradedJob(uint id) => id switch
    {
        1 => 19, 2 => 20, 3 => 21, 4 => 22, 5 => 23, 6 => 24, 7 => 25, 26 => 27, 29 => 30,
        _ => id
    };
}
