using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using XSkillSpeak.Core;

internal static class PresetCallErrors
{
    private static readonly Dictionary<string, ParameterInfo[]> Parameters = typeof(PresetTools)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public)
        .Select(method => (Method: method, Tool: method.GetCustomAttribute<McpServerToolAttribute>()))
        .Where(item => item.Tool?.Name is not null)
        .ToDictionary(item => item.Tool!.Name!, item => item.Method.GetParameters(), StringComparer.Ordinal);

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (context, cancellation) =>
    {
        if (context.Params is { } request && Parameters.TryGetValue(request.Name, out var parameters))
        {
            foreach (var parameter in parameters)
            {
                if (request.Arguments?.TryGetValue(parameter.Name!, out var argument) != true)
                {
                    if (!parameter.HasDefaultValue) return Error($"Supply '{parameter.Name}'.");
                    continue;
                }

                try { argument.Deserialize(parameter.ParameterType, PresetFormat.Json); }
                catch (JsonException) { return Error(InvalidArgument(parameter)); }
            }
        }

        try { return await next(context, cancellation); }
        catch (InvalidDataException error) { return Error(error.Message); }
        catch (PresetRevisionException error) { return Error(error.Message); }
        catch (ArgumentException error) when (error.ParamName == "moveToRoot")
        {
            return Error("Choose either 'parentId' or 'moveToRoot'.");
        }
        catch (JsonException) { return Error("The preset file contains invalid JSON. Correct it in XSkillSpeak before retrying."); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error("The preset file is unavailable. Check the path and permissions, then retry.");
        }
    };

    private static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }]
    };

    private static string InvalidArgument(ParameterInfo parameter)
    {
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (type.IsEnum)
        {
            var values = Enum.GetNames(type).Select(JsonNamingPolicy.CamelCase.ConvertName);
            return $"'{parameter.Name}' must be one of: {string.Join(", ", values)}.";
        }

        if (type == typeof(Guid)) return $"'{parameter.Name}' must be a valid UUID from list_presets.";
        if (type == typeof(Conditions)) return "'conditions' has an invalid value. Check the formats returned by find_conditions.";
        return $"'{parameter.Name}' has an invalid value. Check its type in tools/list.";
    }
}
