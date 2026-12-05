# XSkillSpeak

在《最终幻想 XIV》中按技能触发聊天命令或原生宏。每条规则可选择成功或尝试时触发，并按职业、地图、角色状态等条件筛选。把一套台词放进主题包，就能一起启用或停用。

A Dalamud plugin for skill-triggered chat input, native macros, and theme packs. The settings window and the local MCP server share the same presets.

## 安装与使用 · Install and use

1. 在发布页下载适合你的客户端的 XSkillSpeak 压缩包并解压。国服和国际服构建均使用 Dalamud API 15。 [GitHub Releases](https://github.com/uiharuayako/XSkillSpeak/releases)
2. 在游戏内打开 `/xlsettings`，进入 Experimental（实验性功能），把解压目录中的 `XSkillSpeak.dll` 完整路径加入 Dev Plugin Locations（开发插件路径）。保留同目录的 `XSkillSpeak.json` 和 `XSkillSpeak.Core.dll`。
3. 在 `/xlplugins` 启用 XSkillSpeak，输入 `/xskillspeak` 打开设置。新建主题包及分组，然后在组内添加触发。选择技能、时机和命令通道，填写命令并启用触发和祖先分组。
4. 先用 `/echo 测试` 在游戏本地核对。地图条件可用 **使用当前地图** 填入当前 Map ID。区域 ID 是独立的 TerritoryType；同一区域的不同地图或楼层可以有不同 Map ID。

Unzip the build for your client. Add the full path of `XSkillSpeak.dll` to Dalamud's **Dev Plugin Locations** under `/xlsettings` → **Experimental**, keeping the manifest and core DLL alongside it. Enable XSkillSpeak in `/xlplugins` and open `/xskillspeak`. Add a theme, group and rule, then enable the rule and its parent groups. Test with a local `/echo`.

## 触发与命令 · Timing and channels

| Option | Behavior |
| --- | --- |
| 成功 · `confirmed` | Default. Runs after the server reports a player-initiated skill effect from your character. A repeated or multi-target report counts once. Match the reported Action row, including the actual upgraded or transformed row. |
| 尝试 · `attempted` | Runs when a hotbar press, a player-started macro or an XSkillSpeak command submits a skill to the client action manager, including a request rejected by cooldown. Each press counts. Match the client-adjusted Action row at the time of input. Queue retries and internal follow-ups identified by the action manager are excluded. |
| 原生宏 · `nativeMacro` | Submits the entire block to the game's macro engine using temporary storage. Supports native waits and placeholders, up to 15 lines of 180 characters. A new macro may interrupt an unlocked macro through the native game behavior. A locked macro stays active and the new submission reports that the channel is occupied. |
| 聊天输入 · `chatEntry` | Submits each nonblank line as normal chat input. The game handles its own commands and Dalamud intercepts registered slash commands through the usual path. Macro waits belong in the native macro channel. |

成功与尝试规则分别按预设顺序匹配，优先执行各自第一条符合条件的规则。开启“继续执行后续匹配规则”可继续匹配同一时机的下一条。键位上显示的升级技能或变形技能应选实际生效的技能行。尝试模式涵盖进入游戏动作管理器的请求。其他插件直接调用同一入口时，客户端的参数无法区分来源。原生台词宏可按游戏原有行为打断未锁定的宏，锁定中的宏会继续运行。

Rules run in tree order within their own timing, stopping after the first match unless passthrough is enabled. A skill command from either channel can trigger any eligible rule, including the rule that submitted it. New skill events are processed on a later game frame, with up to 32 events per frame. A repeating rule stays active until its conditions change or it is disabled. To stop one, disable and save that rule or its theme pack. The global Options switch pauses all triggers and clears pending skill events.

两个命令通道发出的技能请求都可以触发其他规则，也可以再次触发自身。新事件会在后续游戏帧处理。停止循环时，停用并保存规则或主题包，也可以在「选项」中关闭总开关并清空待处理事件。

Both timings cover requests/effects identified as `Action` skills. Ground-target confirmation is part of the same attempt. A request that never reaches the client action manager, and utility actions handled by a different system, fall outside that hook. Use the actual localized skill shown on the hotbar to resolve upgraded IDs.

### 判定条件 · Conditions

- Each dimension uses any included value, or accepts all values if the include list is empty. A matching exclusion vetoes the rule. All configured dimensions must pass. Global switches control individual dimensions, exclusions and optional base-class grouping.
- **Map ID** is the player's current Map sheet row. **Territory ID** is the separate TerritoryType row. Apply both when a rule needs both constraints.
- Exact Eorzea time uses inclusive minutes from midnight. Nearby names use `Character Name@HomeWorld` with a three-dimensional radius in yalms. A radius of 150 or more matches any loaded character with that name. World conditions use the currently visited world. Gearset indexes start at zero. For houses, choose **Use current indoor house** from inside an estate. Precise Eorzea time also applies any coarse time selection.
- Activation and deactivation delays apply to the condition window. A matching skill still supplies the trigger event.
- When DynamicBridge is loaded, XSkillSpeak reads registered provider conditions from its **ConditionsManager** contract, including FilterAny and FilterAll. Provider conditions that are disabled, unregistered, or unavailable follow DynamicBridge's skip semantics. The Options page shows the connection status.

动态条件包含角色状态、天气、区域 ID、地图 ID、室内房屋 ID、情感动作、职业、艾欧泽亚时段及精确时间、当前服务器、套装、附近玩家、在线状态、坐骑，以及 DynamicBridge 已注册的外部条件。正向值任选其一，排除优先，各条件类型同时满足。

## 主题包与 JSON · Theme packs and presets

简中主题「基础台词包 · 玩家原话」收录 13 条可核对的 PvE 小队宏台词。开场搭档、坦克无敌和坦克换仇默认开启，团队减伤和战斗复活可按需启用。已有旧版「小队协作」时，请先停用旧包再导入。[下载、逐条出处与 15 项待补写技能](presets/zh-CN/)

The preset file is versioned JSON with ordered arrays at `roots` and `children`. A theme is a top-level group. A folder may contain more groups and triggers. Enable or disable a theme to switch all its descendants together. The **Import / export** view copies a whole document or one subtree. Import appends copies with fresh IDs. For a full document imported into an empty collection, the imported global options apply. An existing collection keeps its options.

This sample imports an inactive theme with one Paladin trigger. Select your localized skill in the UI to adapt the example.

```json
{
  "kind": "theme",
  "name": "轻声战报",
  "enabled": false,
  "children": [
    {
      "kind": "group",
      "name": "骑士",
      "children": [
        {
          "kind": "trigger",
          "name": "先锋剑",
          "trigger": {
            "actionId": 9,
            "timing": "confirmed",
            "channel": "nativeMacro",
            "commands": "/echo 先锋剑命中\n/wait 2\n/echo 准备下一击",
            "conditions": {
              "values": { "job": { "include": ["19"], "exclude": [] } }
            }
          }
        }
      ]
    }
  ]
}
```

## MCP · 配置代理

In the plugin, open **Import / export** → **Copy file path**. Give the copied `presets.json` path to the local stdio server. The plugin publishes localized skill and condition catalogs alongside the preset file once its game data has loaded. Keep the server's published files in the same directory.

在插件内用「导入 / 导出 → 复制文件路径」取得实际预设文件路径，填入 MCP 配置。插件载入游戏数据后会写出本机语言的技能、地图和条件目录。游戏与代理修改同一份配置，打开的草稿遇到外部修改会提示重新载入。

Example client configuration using the bundled framework-dependent executable, with .NET 10 installed:

```json
{
  "mcpServers": {
    "xskillspeak": {
      "command": "dotnet",
      "args": [
        "C:/Tools/XSkillSpeak.Mcp/XSkillSpeak.Mcp.dll",
        "--presets",
        "C:/path/from/plugin/presets.json"
      ]
    }
  }
}
```

- `list_presets` returns the hierarchy, stable node IDs and revision. Pass an ID to inspect a subtree.
- `find_skills` accepts a localized name, numeric ID and optional job ID. Results mark PvP actions as `isPvP`. `find_conditions` describes the formats and accepts a dimension plus a localized name or ID.
- `create_group` accepts `name`, optional `parentId` and `theme`. Use the returned ID to group subsequent triggers.
- `save_trigger` accepts `name`, `actionId`, `channel`, multiline `commands`, optional `timing`, `conditions` and `parentId`. Set `triggerId` to update an existing trigger. Omitted timing defaults to `confirmed` on creation and retains the existing timing on edits. Newly created triggers start disabled by default.
- `configure_preset` renames, moves, enables or disables an existing rule or group. All writes accept `expectedRevision` for optimistic concurrency.

Example `save_trigger` arguments use a hypothetical group ID and map IDs. Look up IDs before use.

```json
{
  "name": "地图内尝试",
  "actionId": 9,
  "parentId": "00000000-0000-4000-8000-000000000001",
  "timing": "attempted",
  "channel": "chatEntry",
  "commands": "/echo 尝试使用先锋剑",
  "conditions": {
    "values": {
      "job": { "include": ["19"], "exclude": [] },
      "map": { "include": ["14"], "exclude": ["16"] }
    }
  }
}
```

## Build and checks

Use .NET 10 SDK and a matching regional Dalamud API 15 reference directory. Set `DALAMUD_HOME` to the directory containing `Dalamud.dll` and `FFXIVClientStructs.dll` before building. Build once with the CN references and once with the Global references when distributing both.

```powershell
$env:DALAMUD_HOME = 'C:/path/to/Dalamud/Hooks/dev'
dotnet build Plugin/XSkillSpeak.csproj -c Release -t:Rebuild
dotnet publish Mcp/XSkillSpeak.Mcp.csproj -c Release --no-self-contained
dotnet run --project Checks/XSkillSpeak.Checks.csproj
```

The plugin build produces the DLL, manifest and package under `Plugin/bin/Release`. MCP publishes to `Mcp/bin/Release/net10.0/publish`. The fixture suite exercises rule matching, action request and confirmation gates, dispatch, provider conditions, preset edits and persistence outside the game.

Licensed under GNU AGPL v3. The condition behavior follows the retained condition types from DynamicBridge. [License](LICENSE) · [DynamicBridge source](https://github.com/NightmareXIV/DynamicBridge/tree/d3beec310971a33c62ae711de6359c813800dad7/DynamicBridge)
