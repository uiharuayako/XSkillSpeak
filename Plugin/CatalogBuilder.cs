using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using XSkillSpeak.Core;
using Skill = Lumina.Excel.Sheets.Action;

namespace XSkillSpeak;

internal static class CatalogBuilder
{
    // ClassJobCategory columns use invariant job abbreviations, even in the CN sheet.
    // Their positional order is the stable ClassJob row IDs from adventurer to pictomancer.
    private static readonly string[] JobCategoryColumns =
    [
        "ADV", "GLA", "PGL", "MRD", "LNC", "ARC", "CNJ", "THM", "CRP", "BSM", "ARM", "GSM",
        "LTW", "WVR", "ALC", "CUL", "MIN", "BTN", "FSH", "PLD", "MNK", "WAR", "DRG", "BRD",
        "WHM", "BLM", "ACN", "SMN", "SCH", "ROG", "NIN", "MCH", "DRK", "AST", "SAM", "RDM",
        "BLU", "GNB", "DNC", "RPR", "SGE", "VPR", "PCT"
    ];

    public static GameCatalog Build(IDataManager data)
    {
        var jobs = data.GetExcelSheet<ClassJob>()
            .Where(job => job.RowId > 0 && job.Name.ExtractText().Length > 0).ToArray();
        var categoryProperties = jobs
            .Where(job => job.RowId < JobCategoryColumns.Length)
            .Select(job => (Value: PresetFormat.Id(job.RowId),
                Property: typeof(ClassJobCategory).GetProperty(JobCategoryColumns[job.RowId])))
            .Where(candidate => candidate.Property is not null).ToArray();
        var jobCategories = data.GetExcelSheet<ClassJobCategory>().ToDictionary(category => category.RowId, category =>
        {
            object boxed = category;
            return categoryProperties.Where(candidate => candidate.Property!.GetValue(boxed) is true)
                .Select(candidate => candidate.Value).ToArray();
        });
        var jobIds = jobs.Select(job => job.RowId).ToHashSet();
        var skills = new List<SkillEntry>();
        foreach (var row in data.GetExcelSheet<Skill>())
        {
            if (row.RowId == 0 || (!row.IsPlayerAction && !row.IsPvP)) continue;

            var jobsForSkill = jobCategories.GetValueOrDefault(row.ClassJobCategory.RowId, []);
            if (jobsForSkill.Length == 0 && jobIds.Contains(row.ClassJob.RowId))
                jobsForSkill = [PresetFormat.Id(row.ClassJob.RowId)];
            if (!row.IsPlayerAction && jobsForSkill.Length == 0) continue;

            var name = row.Name.ExtractText();
            if (name.Length > 0) skills.Add(new(row.RowId, name, jobsForSkill, row.IsPvP));
        }

        Dictionary<Dimension, CatalogEntry[]> catalog = new()
        {
            [Dimension.State] = PresetFormat.BuiltInValues(Dimension.State),
            [Dimension.Time] = PresetFormat.BuiltInValues(Dimension.Time),
            [Dimension.Job] = Entries(jobs.Select(row => (row.RowId, row.Name.ExtractText()))),
            [Dimension.Map] = Entries(data.GetExcelSheet<Map>().Select(row =>
                (row.RowId, MapName(row)))),
            [Dimension.Territory] = Entries(data.GetExcelSheet<TerritoryType>().Select(row =>
                (row.RowId, FirstText(Place(row.PlaceName), Place(row.PlaceNameZone), row.Name.ExtractText())))),
            [Dimension.Weather] = Entries(data.GetExcelSheet<Weather>().Select(row => (row.RowId, row.Name.ExtractText()))),
            [Dimension.World] = Entries(data.GetExcelSheet<World>().Select(row => (row.RowId, row.Name.ExtractText()))),
            [Dimension.Emote] = Entries(data.GetExcelSheet<Emote>().Where(row => row.RowId is not (89 or 99 or 100))
                .Select(row => (row.RowId, row.Name.ExtractText()))),
            [Dimension.Mount] = Entries(data.GetExcelSheet<Mount>().Select(row => (row.RowId, row.Singular.ExtractText()))),
            [Dimension.OnlineStatus] = Entries(data.GetExcelSheet<OnlineStatus>().Select(row => (row.RowId, row.Name.ExtractText())))
        };
        return new(data.Language.ToString(), skills.OrderBy(row => row.Name).ThenBy(row => row.Id).ToArray(), catalog, []);
    }

    private static string MapName(Map row)
    {
        var major = FirstText(Place(row.PlaceName), Place(row.TerritoryType.ValueNullable?.PlaceName ?? default), row.Id.ExtractText());
        var floor = Place(row.PlaceNameSub);
        return string.IsNullOrWhiteSpace(floor) || major == floor ? major : $"{major} / {floor}";
    }

    private static string Place(RowRef<PlaceName> place) => place.ValueNullable?.Name.ExtractText() ?? "";
    private static string FirstText(params string[] names) => names.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "";
    private static CatalogEntry[] Entries(IEnumerable<(uint Id, string Name)> values) =>
        values.Where(row => !string.IsNullOrWhiteSpace(row.Name)).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new CatalogEntry(PresetFormat.Id(row.Id), row.Name)).ToArray();
}
