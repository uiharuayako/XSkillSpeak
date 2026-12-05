using System.Collections;
using System.Reflection;
using XSkillSpeak.Core;

namespace XSkillSpeak;

internal sealed record ProviderSnapshot(string Status, Dictionary<string, ProviderState> Values, ProviderCatalog[] Catalog);

internal static class BridgeProviders
{
    private const string AssemblyName = "DynamicBridge";
    private const BindingFlags InstanceFields = BindingFlags.Public | BindingFlags.Instance;

    public static ProviderSnapshot Read(bool pluginLoaded, bool includeCatalog)
    {
        if (!pluginLoaded) return new("NotLoaded", [], []);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != AssemblyName) continue;

            var plugin = assembly.GetType("DynamicBridge.DynamicBridge")?.GetField("P",
                BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (plugin is null) continue;
            var manager = plugin.GetType().GetField("ConditionsManager", InstanceFields)?.GetValue(plugin);
            if (manager is null) continue;
            return FromManager(manager, includeCatalog);
        }

        return new("Unsupported", [], []);
    }

    internal static ProviderSnapshot FromManager(object manager, bool includeCatalog)
    {
        if (manager.GetType().GetField("conditions", InstanceFields)?.GetValue(manager) is not IDictionary registered)
            return new("Unsupported", [], []);

        Dictionary<string, ProviderState> result = [];
        List<ProviderCatalog> definitions = [];
        foreach (DictionaryEntry provider in registered)
        {
            if (provider.Key is not string pluginId || provider.Value is not IDictionary fields)
                return new("Unsupported", [], []);

            foreach (DictionaryEntry field in fields)
            {
                if (field.Key is not string key || field.Value is null) return new("Unsupported", [], []);
                var filter = field.Value;
                var type = filter.GetType();
                FilterMode? mode = type.Name switch
                {
                    "ExtraConditionFilterAny" => FilterMode.Any,
                    "ExtraConditionFilterAll" => FilterMode.All,
                    _ => null
                };
                if (mode is null || type.GetField("currentItems", InstanceFields)?.GetValue(filter)
                        is not IEnumerable<string> items)
                    return new("Unsupported", [], []);

                result[PresetFormat.ProviderKey(pluginId, key)] = new(mode.Value, new(items, StringComparer.Ordinal));
                if (!includeCatalog) continue;

                var label = type.GetField("label", InstanceFields)?.GetValue(filter) as string ?? key;
                var options = type.GetField("allItems", InstanceFields)?.GetValue(filter)
                    as IEnumerable<(string Key, string Label)> ?? [];
                definitions.Add(new(pluginId, key, label, mode.Value,
                    options.Select(item => new CatalogEntry(item.Key, item.Label)).ToArray()));
            }
        }

        return new("Connected", result, definitions.ToArray());
    }
}
