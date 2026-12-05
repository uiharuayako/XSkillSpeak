using System.Numerics;
using Dalamud.Bindings.ImGui;
using XSkillSpeak.Core;

namespace XSkillSpeak;

internal sealed partial class SettingsWindow(Plugin plugin, bool chinese)
{
    private bool open;
    private string search = "";
    private bool optionsOpen;
    private bool exchangeOpen;
    private string exchange = "";
    private string uiMessage = "";
    private PresetNode? draft;
    private Guid? parentForNew;
    private Guid? moveTo;
    private long draftRevision;
    private bool changed;
    private bool isNew;
    private string skillQuery = "";
    private string skillJob = "";
    private Dimension dimension = Dimension.Job;
    private string valueSearch = "";
    private string valueInput = "";
    private bool exclude;
    private int startMinute;
    private int endMinute = 1440;
    private string nearbyName = "";
    private float distance = 20;
    private string providerPlugin = "";
    private string providerKey = "";

    public void Open() => open = true;

    private string T(string en, string zh) => chinese ? zh : en;
    private string RowLabel(PresetNode node) => node.Kind == NodeKind.Trigger
        ? SkillName(node.Trigger!.ActionId) : node.Kind == NodeKind.Theme ? T("Theme pack", "主题包") : T("Group", "分组");

    public void Draw()
    {
        if (!open) return;

        ImGui.SetNextWindowSize(new Vector2(980, 650), ImGuiCond.FirstUseEver);
        var visible = ImGui.Begin("XSkillSpeak", ref open, ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!visible) return;
            Synchronize();
            DrawToolbar();

            var content = ImGui.GetContentRegionAvail();
            var leftWidth = Math.Clamp(content.X * .30f, 185f, 340f);
            if (ImGui.BeginChild("preset-tree", new Vector2(leftWidth, 0), true))
            {
                if (ImGui.Selectable(T("All presets", "全部预设") + "##root", draft is null))
                    Select(null);
                DrawNodes(plugin.Document.Roots);
                if (plugin.Document.Roots.Length == 0)
                    ImGui.TextWrapped(T("Create a group, theme pack, or skill trigger.", "新建分组、主题包或技能触发。"));
            }
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("preset-editor", new Vector2(0, 0), true))
            {
                if (exchangeOpen) DrawExchange();
                else if (optionsOpen) DrawOptions();
                else DrawEditor();
            }
            ImGui.EndChild();
        }
        finally { ImGui.End(); }
    }

    private void DrawToolbar()
    {
        var running = plugin.CanRun;
        ImGui.TextColored(running ? new Vector4(.41f, .85f, .68f, 1) : new Vector4(1, .68f, .42f, 1),
            running ? T("Triggers enabled", "触发已启用") : T("Triggers paused", "触发已暂停"));
        ImGui.SameLine();
        ImGui.TextDisabled(T("Map", "地图") + $" #{plugin.MapId}   " + T("Territory", "区域") + $" #{plugin.TerritoryId}");
        var searchWidth = Math.Min(220f, ImGui.GetContentRegionAvail().X);
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8f, ImGui.GetWindowContentRegionMax().X - searchWidth));
        ImGui.SetNextItemWidth(searchWidth);
        ImGui.InputTextWithHint("##preset-search", T("Search presets and skills", "搜索预设与技能"), ref search, 160);

        if (ImGui.Button(T("+ Group", "+ 分组"))) NewDraft(NodeKind.Group);
        ImGui.SameLine();
        if (ImGui.Button(T("+ Theme", "+ 主题包"))) NewDraft(NodeKind.Theme);
        ImGui.SameLine();
        if (ImGui.Button(T("+ Trigger", "+ 触发"))) NewDraft(NodeKind.Trigger);
        ImGui.SameLine();
        if (ImGui.Button(T("Options", "选项")))
        {
            optionsOpen = !optionsOpen;
            exchangeOpen = false;
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Import / export", "导入 / 导出")))
        {
            exchangeOpen = !exchangeOpen;
            optionsOpen = false;
        }

        var status = string.Join("  ", new[] { plugin.HookError, plugin.Status, uiMessage }.Where(text => text.Length > 0));
        if (status.Length > 0) ImGui.TextWrapped(status);
        ImGui.Separator();
    }

    private void DrawNodes(IEnumerable<PresetNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (!Matches(node)) continue;
            ImGui.PushID(node.Id.ToString());
            var flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick;
            if (node.Kind == NodeKind.Trigger) flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;
            else if (search.Length > 0) ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            else flags |= ImGuiTreeNodeFlags.DefaultOpen;
            if (draft?.Id == node.Id) flags |= ImGuiTreeNodeFlags.Selected;
            if (!node.Enabled) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);

            var label = node.Kind == NodeKind.Theme ? T("[Theme] ", "[主题包] ") + node.Name : node.Name;
            if (node.Kind == NodeKind.Trigger) label += $"  ·  #{node.Trigger!.ActionId}";
            var expanded = ImGui.TreeNodeEx(label + "###node", flags);
            if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen()) Select(node);
            if (!node.Enabled) ImGui.PopStyleColor();
            if (expanded && node.Kind != NodeKind.Trigger)
            {
                DrawNodes(node.Children);
                ImGui.TreePop();
            }
            ImGui.PopID();
        }
    }

    private bool Matches(PresetNode node) =>
        search.Length == 0 || Match(node.Name, search)
        || (node.Trigger is { } rule && Match(SkillName(rule.ActionId), search))
        || node.Children.Any(Matches);

    private void DrawEditor()
    {
        if (draft is not { } node)
        {
            ImGui.TextDisabled(T("Select a preset in the list.", "从列表选择一个预设。"));
            return;
        }

        ImGui.TextDisabled(RowLabel(node));
        if (isNew && parentForNew is { } parent && PresetTree.Find(plugin.Document, parent) is { } parentNode)
            ImGui.TextDisabled(T("In ", "所在分组 ") + parentNode.Name);

        var enabled = node.Enabled;
        if (ImGui.Checkbox(T("Enabled", "已启用"), ref enabled)) Change(node = node with { Enabled = enabled });
        if (node.Kind == NodeKind.Theme)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(T("Applies to all rules in this theme", "控制主题包内的所有规则"));
        }

        var name = node.Name;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##preset-name", T("Preset name", "预设名称"), ref name, 256))
            Change(node = node with { Name = name });

        if (node.Trigger is { } rule) DrawTrigger(node, rule);

        if (ImGui.Button(T("Save", "保存"))) Save();
        ImGui.SameLine();
        if (ImGui.Button(T("Reload", "重新载入")))
            Select(isNew ? null : PresetTree.Find(plugin.Document, node.Id));
        if (changed && draftRevision != plugin.Document.Revision)
            ImGui.TextWrapped(T("Presets changed elsewhere. Reload your selection before saving.",
                "预设已在其他位置修改。保存前请重新载入当前预设。"));

        if (isNew) return;
        ImGui.Separator();
        if (ImGui.Button(T("Move up", "上移"))) Apply(doc => PresetTree.Reorder(doc, node.Id, -1), () => SyncSelection(node.Id));
        ImGui.SameLine();
        if (ImGui.Button(T("Move down", "下移"))) Apply(doc => PresetTree.Reorder(doc, node.Id, 1), () => SyncSelection(node.Id));
        ImGui.SameLine();
        if (ImGui.Button(T("Delete…", "删除…"))) ImGui.OpenPopup("delete-preset");
        if (ImGui.BeginPopup("delete-preset"))
        {
            ImGui.TextWrapped(T("Delete this preset and its descendants?", "删除此预设及其全部子项？"));
            if (ImGui.Button(T("Delete preset", "删除预设")))
            {
                Apply(doc => PresetTree.Remove(doc, node.Id), () => Select(null));
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }

        if (node.Kind != NodeKind.Theme)
        {
            var destination = moveTo.HasValue ? PresetTree.Find(plugin.Document, moveTo.Value)?.Name : null;
            if (ImGui.BeginCombo(T("Destination", "目标分组"), destination ?? T("Root", "根目录")))
            {
                if (ImGui.Selectable(T("Root", "根目录"), moveTo is null)) moveTo = null;
                var excluded = PresetTree.Traverse([node]).Select(item => item.Id).ToHashSet();
                foreach (var (id, path) in GroupPaths(plugin.Document.Roots, "", excluded))
                    if (ImGui.Selectable(path + "##" + id, id == moveTo)) moveTo = id;
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            if (ImGui.Button(T("Move", "移动"))) Apply(doc => PresetTree.Move(doc, node.Id, moveTo), () => SyncSelection(node.Id));
        }
    }

    private void DrawTrigger(PresetNode node, Trigger rule)
    {
        ImGui.Separator();
        DrawSkillPicker(ref rule);
        if (ImGui.BeginCombo(T("Trigger timing", "触发时机"), TimingLabel(rule.Timing)))
        {
            foreach (var timing in Enum.GetValues<TriggerTiming>())
                if (ImGui.Selectable(TimingLabel(timing), rule.Timing == timing)) rule = rule with { Timing = timing };
            ImGui.EndCombo();
        }

        if (ImGui.BeginCombo(T("Command channel", "命令通道"), ChannelLabel(rule.Channel)))
        {
            foreach (var channel in Enum.GetValues<CommandChannel>())
                if (ImGui.Selectable(ChannelLabel(channel), rule.Channel == channel)) rule = rule with { Channel = channel };
            ImGui.EndCombo();
        }

        var text = rule.Commands;
        if (ImGui.InputTextMultiline("##commands", ref text, 65535, new Vector2(-1, 115)))
            rule = rule with { Commands = text };
        ImGui.TextDisabled(rule.Channel == CommandChannel.NativeMacro
            ? T("Native waits · 15 lines maximum", "支持原生等待 · 最多 15 行")
            : T("Game chat input · executes each line in order", "通过游戏聊天输入框按行提交"));

        if (ImGui.CollapsingHeader(T("Conditions", "判定条件"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            var conditions = DrawConditions(rule.Conditions);
            if (conditions != rule.Conditions) rule = rule with { Conditions = conditions };
        }

        if (ImGui.CollapsingHeader(T("Order and delays", "优先级与延时")))
        {
            var passthrough = rule.Passthrough;
            var activate = rule.ActivationDelayMs;
            var deactivate = rule.DeactivationDelayMs;
            if (ImGui.Checkbox(T("Continue to next matching rule", "继续执行后续匹配规则"), ref passthrough))
                rule = rule with { Passthrough = passthrough };
            if (ImGui.InputInt(T("Activation delay (ms)", "启用延时（毫秒）"), ref activate))
                rule = rule with { ActivationDelayMs = Math.Max(0, activate) };
            if (ImGui.InputInt(T("Deactivation delay (ms)", "停用延时（毫秒）"), ref deactivate))
                rule = rule with { DeactivationDelayMs = Math.Max(0, deactivate) };
        }

        if (rule != node.Trigger) Change(node with { Trigger = rule });
    }

    private void DrawSkillPicker(ref Trigger rule)
    {
        if (!ImGui.BeginCombo(T("Skill", "技能"), SkillName(rule.ActionId))) return;
        ImGui.InputTextWithHint("##skill-query", T("Skill name or ID", "技能名称或 ID"), ref skillQuery, 150);
        var jobs = Values(Dimension.Job);
        var jobName = jobs.FirstOrDefault(row => row.Value == skillJob)?.Name ?? T("All jobs", "全部职业");
        if (ImGui.BeginCombo("##skill-job", jobName))
        {
            if (ImGui.Selectable(T("All jobs", "全部职业"), skillJob.Length == 0)) skillJob = "";
            foreach (var row in jobs)
                if (ImGui.Selectable(row.Name + "##job" + row.Value, skillJob == row.Value)) skillJob = row.Value;
            ImGui.EndCombo();
        }
        foreach (var skill in plugin.Catalog.Skills.Where(skill => (skillJob.Length == 0 || skill.Jobs.Contains(skillJob))
            && (Match(skill.Name, skillQuery) || Match(PresetFormat.Id(skill.Id), skillQuery))).Take(100))
        {
            if (ImGui.Selectable(SkillLabel(skill), skill.Id == rule.ActionId))
                rule = rule with { ActionId = skill.Id };
        }
        if (uint.TryParse(skillQuery, out var manual) && manual != 0
            && ImGui.Selectable(T("Use action ID ", "使用技能 ID ") + skillQuery))
            rule = rule with { ActionId = manual };
        ImGui.EndCombo();
    }

    private void DrawOptions()
    {
        var options = plugin.Document.Options;
        var enabled = options.Enabled;
        var negatives = options.AllowNegative;
        var jobs = options.UnifyJobs;
        if (ImGui.Checkbox(T("Enable skill triggers", "启用技能触发"), ref enabled))
            Apply(doc => doc with { Options = doc.Options with { Enabled = enabled } });
        if (ImGui.Checkbox(T("Apply exclusions", "应用排除条件"), ref negatives))
            Apply(doc => doc with { Options = doc.Options with { AllowNegative = negatives } });
        if (ImGui.Checkbox(T("Treat base classes as their upgraded jobs", "将基础职业视作对应的特职"), ref jobs))
            Apply(doc => doc with { Options = doc.Options with { UnifyJobs = jobs } });

        ImGui.Separator();
        foreach (var item in Enum.GetValues<Dimension>())
        {
            var active = !options.DisabledDimensions.Contains(item);
            var locked = item == Dimension.PreciseTime && options.DisabledDimensions.Contains(Dimension.Time);
            ImGui.BeginDisabled(locked);
            if (ImGui.Checkbox(DimensionLabel(item), ref active))
                Apply(doc =>
                {
                    var disabled = doc.Options.DisabledDimensions.ToHashSet();
                    if (active) disabled.Remove(item);
                    else
                    {
                        disabled.Add(item);
                        if (item == Dimension.Time) disabled.Add(Dimension.PreciseTime);
                    }
                    return doc with { Options = doc.Options with { DisabledDimensions = disabled.ToArray() } };
                });
            ImGui.EndDisabled();
            if (locked && active)
                ImGui.TextDisabled(T("Precise time also applies the coarse selection.", "启用精确时段时也会应用粗略时段条件。"));
        }
        ImGui.Separator();
        ImGui.TextDisabled(ProviderStatusLabel());
        foreach (var item in plugin.Catalog.Providers)
        {
            var key = PresetFormat.ProviderKey(item.Plugin, item.Condition);
            var active = !options.DisabledProviderConditions.Contains(key);
            if (ImGui.Checkbox(item.Label + "##" + key, ref active))
                Apply(doc => doc with { Options = doc.Options with
                {
                    DisabledProviderConditions = active ? doc.Options.DisabledProviderConditions.Where(value => value != key).ToArray()
                        : [.. doc.Options.DisabledProviderConditions, key]
                } });
        }
    }

    private void DrawExchange()
    {
        ImGui.TextWrapped(T("Paste or copy preset JSON. Import appends independent copies.",
            "粘贴或复制预设 JSON。导入会追加独立副本。"));
        if (ImGui.Button(T("Export all", "导出全部"))) exchange = PresetStore.Serialize(plugin.Document);
        ImGui.SameLine();
        if (ImGui.Button(T("Export selection", "导出选中项")) && draft is { } source && !isNew)
            exchange = PresetStore.Serialize(PresetTree.Require(plugin.Document, source.Id));
        ImGui.SameLine();
        if (ImGui.Button(T("Copy", "复制"))) ImGui.SetClipboardText(exchange);
        ImGui.SameLine();
        if (ImGui.Button(T("Paste", "粘贴"))) exchange = ImGui.GetClipboardText();
        ImGui.InputTextMultiline("##exchange-json", ref exchange, 1048576, new Vector2(-1, 280));

        if (ImGui.Button(T("Import at root", "导入到根目录"))) Import(null);
        if (draft is { Kind: not NodeKind.Trigger } selected && !isNew)
        {
            ImGui.SameLine();
            if (ImGui.Button(T("Import into selected group", "导入到选中分组"))) Import(selected.Id);
        }
        ImGui.Separator();
        ImGui.TextWrapped(T("MCP preset file", "MCP 预设文件"));
        ImGui.TextWrapped(plugin.ConfigPath);
        if (ImGui.Button(T("Copy file path", "复制文件路径"))) ImGui.SetClipboardText(plugin.ConfigPath);
    }

    private void Import(Guid? parent)
    {
        Apply(doc =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(exchange);
            if (json.RootElement.TryGetProperty("roots", out _))
            {
                var imported = PresetStore.Parse<PresetDocument>(exchange);
                PresetFormat.Validate(imported);
                if (doc.Roots.Length == 0 && parent is null) doc = doc with { Options = imported.Options };
                foreach (var node in imported.Roots)
                    doc = PresetTree.Add(doc, parent, PresetTree.WithNewIds(node));
                return doc;
            }

            var item = PresetStore.Parse<PresetNode>(exchange);
            PresetFormat.Validate(new PresetDocument { Roots = [item] });
            return PresetTree.Add(doc, parent, PresetTree.WithNewIds(item));
        });
    }

    private void Synchronize()
    {
        if (draft is null || changed || isNew || draftRevision == plugin.Document.Revision) return;
        Select(PresetTree.Find(plugin.Document, draft.Id));
    }

    private void Select(PresetNode? node)
    {
        draft = node;
        draftRevision = plugin.Document.Revision;
        changed = isNew = optionsOpen = exchangeOpen = false;
        skillQuery = skillJob = "";
        moveTo = null;
        uiMessage = "";
    }

    private void SyncSelection(Guid id) => Select(PresetTree.Find(plugin.Document, id));

    private void NewDraft(NodeKind kind)
    {
        var parent = kind != NodeKind.Theme && draft is { Kind: not NodeKind.Trigger } && !isNew ? draft.Id : (Guid?)null;
        Select(new PresetNode
        {
            Kind = kind, Enabled = kind == NodeKind.Group,
            Trigger = kind == NodeKind.Trigger ? new Trigger() : null
        });
        isNew = changed = true;
        parentForNew = parent;
    }

    private void Change(PresetNode node)
    {
        draft = node;
        changed = true;
    }

    private void Save()
    {
        if (draft is not { } node) return;
        Apply(doc => isNew ? PresetTree.Add(doc, parentForNew, node) : PresetTree.Edit(doc, node.Id, _ => node),
            () => SyncSelection(node.Id), draftRevision);
    }

    private void Apply(Func<PresetDocument, PresetDocument> edit, Action? onSuccess = null, long? revision = null)
    {
        try
        {
            plugin.Edit(edit, revision ?? plugin.Document.Revision);
            onSuccess?.Invoke();
            uiMessage = "";
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            uiMessage = error.Message;
        }
    }

    private static IEnumerable<(Guid Id, string Path)> GroupPaths(PresetNode[] nodes, string prefix, HashSet<Guid> excluded)
    {
        foreach (var node in nodes)
        {
            if (node.Kind == NodeKind.Trigger || excluded.Contains(node.Id)) continue;
            var path = prefix + node.Name;
            yield return (node.Id, path);
            foreach (var child in GroupPaths(node.Children, path + " / ", excluded))
                yield return child;
        }
    }

    private CatalogEntry[] Values(Dimension dim) =>
        plugin.Catalog.Values.GetValueOrDefault(dim) ?? PresetFormat.BuiltInValues(dim);

    private string SkillName(uint id)
    {
        if (id == 0) return T("Choose a skill", "选择技能");
        var skill = plugin.Catalog.Skills.FirstOrDefault(row => row.Id == id);
        return skill is null ? T("Action", "技能") + $" #{id}" : SkillLabel(skill);
    }

    private static string SkillLabel(SkillEntry skill) =>
        skill.Name + (skill.IsPvP ? " [PvP]" : "") + $"  #{skill.Id}";

    private string TimingLabel(TriggerTiming timing) => timing == TriggerTiming.Confirmed
        ? T("Successful skill use", "技能使用成功") : T("Attempted skill use", "尝试使用技能");

    private string ChannelLabel(CommandChannel channel) => channel == CommandChannel.NativeMacro
        ? T("Native game macro", "原生游戏宏") : T("Chat input / Dalamud commands", "聊天输入 / Dalamud 命令");

    private string ProviderStatusLabel() => plugin.ProviderStatus switch
    {
        "Connected" => T("DynamicBridge connected", "已连接 DynamicBridge"),
        "Unsupported" => T("DynamicBridge provider contract unavailable", "当前 DynamicBridge 版本无法读取外部条件"),
        _ => T("DynamicBridge is not loaded", "DynamicBridge 未加载")
    };

    private static bool Match(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
}
