using Dalamud.Bindings.ImGui;
using XSkillSpeak.Core;

namespace XSkillSpeak;

internal sealed partial class SettingsWindow
{
    private Conditions DrawConditions(Conditions conditions)
    {
        if (ImGui.BeginCombo(T("Condition", "条件类型"), DimensionLabel(dimension)))
        {
            foreach (var item in Enum.GetValues<Dimension>())
            {
                var configured = item switch
                {
                    Dimension.PreciseTime => conditions.PreciseTime.Length > 0,
                    Dimension.NearbyPlayer => conditions.NearbyPlayers.Length > 0,
                    _ => conditions.Values.ContainsKey(item)
                };
                var label = DimensionLabel(item) + (configured ? "  •" : "");
                if (ImGui.Selectable(label, item == dimension))
                {
                    dimension = item;
                    valueInput = valueSearch = "";
                }
            }
            ImGui.EndCombo();
        }

        ImGui.Checkbox(T("Exclude new values", "新增值设为排除条件"), ref exclude);
        conditions = dimension switch
        {
            Dimension.PreciseTime => DrawPreciseTime(conditions),
            Dimension.NearbyPlayer => DrawNearby(conditions),
            _ => DrawSelection(conditions)
        };
        if (ImGui.TreeNode(T("External conditions", "外部插件条件")))
        {
            conditions = DrawProviders(conditions);
            ImGui.TreePop();
        }
        return conditions;
    }

    private Conditions DrawSelection(Conditions conditions)
    {
        var selection = conditions.Values.GetValueOrDefault(dimension) ?? new Selection([], []);
        var available = Values(dimension);
        if (available.Length > 0)
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##condition-value", T("Select a value", "选择条件值")))
            {
                ImGui.InputTextWithHint("##value-search", T("Search by name or ID", "按名称或 ID 搜索"), ref valueSearch, 100);
                foreach (var entry in available.Where(row => Match(ValueLabel(dimension, row), valueSearch)
                    || Match(row.Value, valueSearch)).Take(100))
                {
                    if (ImGui.Selectable(ValueLabel(dimension, entry) + $"  [{entry.Value}]"))
                        selection = AddValue(selection, entry.Value);
                }
                ImGui.EndCombo();
            }
        }

        if (dimension is not (Dimension.State or Dimension.Time))
        {
            ImGui.InputTextWithHint("##value-id", T("Enter a numeric ID", "输入数字 ID"), ref valueInput, 64);
            ImGui.SameLine();
            if (ImGui.Button(T("Add ID", "添加 ID")) && !string.IsNullOrWhiteSpace(valueInput))
            {
                selection = AddValue(selection, valueInput.Trim());
                valueInput = "";
            }
        }

        if (dimension is Dimension.Map or Dimension.Territory)
        {
            var current = dimension == Dimension.Map ? plugin.MapId : plugin.TerritoryId;
            ImGui.BeginDisabled(current == 0);
            if (ImGui.Button((dimension == Dimension.Map ? T("Use current map", "使用当前地图")
                : T("Use current territory", "使用当前区域")) + $" #{current}"))
                selection = AddValue(selection, PresetFormat.Id(current));
            ImGui.EndDisabled();
        }

        if (dimension == Dimension.House)
        {
            var house = plugin.IndoorHouseId;
            ImGui.BeginDisabled(house == 0);
            var label = T("Use current indoor house", "使用当前室内房屋");
            if (ImGui.Button(house == 0 ? label : label + $" #{PresetFormat.Id(house)}"))
                selection = AddValue(selection, PresetFormat.Id(house));
            ImGui.EndDisabled();
        }

        selection = DrawValues(selection, id =>
        {
            var entry = available.FirstOrDefault(row => row.Value == id);
            return entry is null ? id : ValueLabel(dimension, entry) + $" [{id}]";
        });
        if (selection == conditions.Values.GetValueOrDefault(dimension) || (selection.Include.Length == 0 && selection.Exclude.Length == 0
            && !conditions.Values.ContainsKey(dimension))) return conditions;

        var updated = new Dictionary<Dimension, Selection>(conditions.Values);
        if (selection.Include.Length == 0 && selection.Exclude.Length == 0) updated.Remove(dimension);
        else updated[dimension] = selection;
        return conditions with { Values = updated };
    }

    private Selection DrawValues(Selection selection, Func<string, string> label)
    {
        var include = selection.Include;
        var negatives = selection.Exclude;
        var removeInclude = DrawValueList(include, label, false);
        var removeExclude = DrawValueList(negatives, label, true);
        return removeInclude < 0 && removeExclude < 0 ? selection : new(
            include.Where((_, i) => i != removeInclude).ToArray(),
            negatives.Where((_, i) => i != removeExclude).ToArray());
    }

    private int DrawValueList(string[] values, Func<string, string> label, bool negative)
    {
        var remove = -1;
        for (var i = 0; i < values.Length; i++)
        {
            ImGui.PushID($"{negative}-{i}");
            if (ImGui.SmallButton(T("Remove", "移除"))) remove = i;
            ImGui.SameLine();
            ImGui.TextUnformatted((negative ? T("Exclude ", "排除 ") : T("Include ", "包含 ")) + label(values[i]));
            ImGui.PopID();
        }
        return remove;
    }

    private Selection AddValue(Selection selection, string value)
    {
        if (exclude)
            return selection with
            {
                Exclude = selection.Exclude.Append(value).Distinct(StringComparer.Ordinal).ToArray(),
                Include = selection.Include.Where(item => item != value).ToArray()
            };
        return selection with
        {
            Include = selection.Include.Append(value).Distinct(StringComparer.Ordinal).ToArray(),
            Exclude = selection.Exclude.Where(item => item != value).ToArray()
        };
    }

    private Conditions DrawPreciseTime(Conditions conditions)
    {
        ImGui.TextDisabled(T("Inclusive Eorzea minutes since midnight (0–1440).", "艾欧泽亚时间，午夜后的分钟数（0–1440，含端点）。"));
        ImGui.InputInt(T("Start minute", "开始分钟"), ref startMinute);
        ImGui.InputInt(T("End minute", "结束分钟"), ref endMinute);
        if (ImGui.Button(T("Add time interval", "添加时间段")))
            return conditions with { PreciseTime = [.. conditions.PreciseTime, new(startMinute, endMinute, exclude)] };

        var index = DrawValueList(conditions.PreciseTime.Select(range =>
            (range.Exclude ? "− " : "+ ") + $"{range.StartMinute}–{range.EndMinute}").ToArray(), value => value, false);
        return index < 0 ? conditions : conditions with
        {
            PreciseTime = conditions.PreciseTime.Where((_, i) => i != index).ToArray()
        };
    }

    private Conditions DrawNearby(Conditions conditions)
    {
        ImGui.InputTextWithHint("##nearby-name", T("Character Name@HomeWorld", "角色名@原属服务器"), ref nearbyName, 160);
        ImGui.InputFloat(T("Radius (yalms)", "距离（星码）"), ref distance);
        ImGui.TextDisabled(T("150 matches any loaded player with this name.", "150 表示匹配已加载的同名玩家，无距离限制。"));
        if (ImGui.Button(T("Add nearby player", "添加附近玩家")))
            return conditions with { NearbyPlayers = [.. conditions.NearbyPlayers, new(nearbyName.Trim(), distance, exclude)] };

        var index = DrawValueList(conditions.NearbyPlayers.Select(player =>
            (player.Exclude ? "− " : "+ ") + $"{player.Name}  {player.Distance:g}").ToArray(), value => value, false);
        return index < 0 ? conditions : conditions with
        {
            NearbyPlayers = conditions.NearbyPlayers.Where((_, i) => i != index).ToArray()
        };
    }

    private Conditions DrawProviders(Conditions conditions)
    {
        ImGui.TextDisabled(ProviderStatusLabel());
        var key = PresetFormat.ProviderKey(providerPlugin, providerKey);
        var available = plugin.Catalog.Providers.FirstOrDefault(row => PresetFormat.ProviderKey(row.Plugin, row.Condition) == key);
        if (ImGui.BeginCombo(T("Provider condition", "插件条件"), available?.Label ?? key))
        {
            foreach (var item in plugin.Catalog.Providers)
            {
                if (ImGui.Selectable(item.Label + " (" + item.Plugin + ")##" + item.Condition, item == available))
                {
                    providerPlugin = item.Plugin;
                    providerKey = item.Condition;
                }
            }
            ImGui.EndCombo();
        }
        ImGui.InputText(T("Plugin ID", "插件 ID"), ref providerPlugin, 120);
        ImGui.InputText(T("Condition key", "条件键"), ref providerKey, 120);

        var selected = conditions.Providers.FirstOrDefault(item => item.Plugin == providerPlugin && item.Condition == providerKey);
        var selection = selected?.Values ?? new([], []);
        var providerOptions = available?.Values ?? [];
        if (providerOptions.Length > 0 && ImGui.BeginCombo(T("Provider value", "条件值"), T("Select a value", "选择条件值")))
        {
            foreach (var item in providerOptions)
                if (ImGui.Selectable(item.Name + "##" + item.Value)) selection = AddValue(selection, item.Value);
            ImGui.EndCombo();
        }
        ImGui.InputText(T("Value ID", "值 ID"), ref valueInput, 150);
        ImGui.SameLine();
        if (ImGui.Button(T("Add value", "添加条件值")) && !string.IsNullOrWhiteSpace(valueInput))
        {
            selection = AddValue(selection, valueInput.Trim());
            valueInput = "";
        }

        selection = DrawValues(selection, value => providerOptions.FirstOrDefault(item => item.Value == value)?.Name ?? value);
        foreach (var item in conditions.Providers)
        {
            if (ImGui.SmallButton($"{item.Plugin}/{item.Condition}##external"))
            {
                providerPlugin = item.Plugin;
                providerKey = item.Condition;
            }
        }

        if (selection == selected?.Values || (selected is null && selection.Include.Length + selection.Exclude.Length == 0))
            return conditions;

        var filters = conditions.Providers.Where(item => item != selected).ToList();
        if (selection.Include.Length + selection.Exclude.Length > 0)
            filters.Add(new ProviderFilter(providerPlugin.Trim(), providerKey.Trim(), selection));
        return conditions with { Providers = filters.ToArray() };
    }

    private string DimensionLabel(Dimension dim) => dim switch
    {
        Dimension.State => T("Character state", "角色状态"),
        Dimension.Weather => T("Current weather", "当前天气"),
        Dimension.Territory => T("Territory ID", "区域 ID"),
        Dimension.Map => T("Map ID", "地图 ID"),
        Dimension.House => T("Indoor house ID", "室内房屋 ID"),
        Dimension.Emote => T("Emote", "情感动作"),
        Dimension.Job => T("Job", "职业"),
        Dimension.Time => T("Eorzea time", "艾欧泽亚时段"),
        Dimension.PreciseTime => T("Precise Eorzea time", "精确艾欧泽亚时间"),
        Dimension.World => T("Current world", "当前服务器"),
        Dimension.Gearset => T("Gearset index (0-based)", "套装索引（从 0 开始）"),
        Dimension.NearbyPlayer => T("Nearby player", "附近玩家"),
        Dimension.OnlineStatus => T("Online status", "在线状态"),
        Dimension.Mount => T("Mount", "坐骑"),
        _ => dim.ToString()
    };

    private string ValueLabel(Dimension dim, CatalogEntry entry)
    {
        if (dim == Dimension.State)
            return entry.Value switch
            {
                nameof(PlayerState.Floating) => T("Floating", "漂浮"),
                nameof(PlayerState.Swimming) => T("Swimming", "游泳"),
                nameof(PlayerState.Diving) => T("Diving", "潜水"),
                nameof(PlayerState.MountedOnGround) => T("Mounted on ground", "地面骑乘"),
                nameof(PlayerState.FlyingInAir) => T("Flying in air", "空中飞行"),
                nameof(PlayerState.FlyingUnderwater) => T("Mounted underwater", "水下骑乘"),
                nameof(PlayerState.WadingInWater) => T("Wading", "涉水"),
                nameof(PlayerState.WatchingCutscene) => T("Watching cutscene", "观看过场动画"),
                nameof(PlayerState.InCombat) => T("In combat", "战斗中"),
                nameof(PlayerState.Dead) => T("Dead", "倒下"),
                nameof(PlayerState.Crafting) => T("Crafting", "制作中"),
                nameof(PlayerState.WeaponDrawn) => T("Weapon drawn", "拔出武器"),
                _ => entry.Name
            };
        if (dim == Dimension.Time)
            return entry.Value switch
            {
                nameof(EorzeaPeriod.Dawn) => T("Dawn (05:00–07:00)", "黎明（05:00–07:00）"),
                nameof(EorzeaPeriod.Morning) => T("Morning (07:00–12:00)", "上午（07:00–12:00）"),
                nameof(EorzeaPeriod.Day) => T("Afternoon (12:00–17:00)", "下午（12:00–17:00）"),
                nameof(EorzeaPeriod.Dusk) => T("Dusk (17:00–19:00)", "黄昏（17:00–19:00）"),
                nameof(EorzeaPeriod.Evening) => T("Evening (19:00–22:00)", "傍晚（19:00–22:00）"),
                nameof(EorzeaPeriod.Night) => T("Night (22:00–05:00)", "夜间（22:00–05:00）"),
                _ => entry.Name
            };
        return entry.Name;
    }
}
