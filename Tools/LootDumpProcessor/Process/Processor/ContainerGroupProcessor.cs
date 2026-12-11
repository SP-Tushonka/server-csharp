using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using LootDumpProcessor.Logger;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace LootDumpProcessor.Process.Processor;

public static class ContainerGroupProcessor
{
    // Maps with fewer raid starts keep the group sizes from the client scenes
    private const int MinimumRaids = 50;

    private static readonly JsonSerializerOptions _writeOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NewLine = "\n",
    };

    /// <summary>
    ///     Size every container group of the server's statics.json from the raid starts. The scenes set smaller groups than
    ///     live spawns, so each group gets the range of raids whose middle is the live mean
    /// </summary>
    /// <param name="containersPerRaid">Container ids each raid start spawned, by map</param>
    /// <param name="staticContainers">Static containers made from the same raid starts, by map</param>
    /// <returns>statics.json text with the new group sizes, by map</returns>
    public static Dictionary<string, string> CreateContainerGroups(
        Dictionary<string, List<HashSet<string>>> containersPerRaid,
        Dictionary<string, StaticContainerDetails> staticContainers
    )
    {
        var dataLocation = LootDumpProcessorContext.GetConfig().ServerDataLocation!;
        var locationConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(dataLocation, "configs", "location.json")))!;
        var notRandomised = locationConfig["containerRandomisationSettings"]!["containerTypesToNotRandomise"]!
            .AsArray()
            .Select(node => node!.GetValue<string>())
            .ToHashSet();

        var result = new Dictionary<string, string>();
        foreach (var (mapId, raids) in containersPerRaid)
        {
            var path = Path.Combine(dataLocation, "database", "locations", mapId, "statics.json");
            if (raids.Count < MinimumRaids || !File.Exists(path) || !staticContainers.TryGetValue(mapId, out var details))
            {
                continue;
            }

            var randomised = details
                .StaticContainers.Where(container =>
                    container.Probability != 1
                    && !container.Template!.IsAlwaysSpawn
                    && !notRandomised.Contains(container.Template.Items.First().Template.ToString())
                )
                .Select(container => container.Template!.Id)
                .ToHashSet();

            var text = File.ReadAllText(path);
            var statics = JsonNode.Parse(text)!;
            var members = statics["containers"]!
                .AsObject()
                .Where(entry => randomised.Contains(entry.Key))
                .GroupBy(entry => entry.Value!["groupId"]!.GetValue<string>(), entry => entry.Key)
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var (groupId, sizes) in statics["containersGroups"]!.AsObject())
            {
                if (!members.TryGetValue(groupId, out var ids))
                {
                    continue;
                }

                var counts = raids.Select(spawned => ids.Count(spawned.Contains)).ToList();
                var size = Size(counts);
                if (LoggerFactory.GetInstance().CanBeLogged(LogLevel.Info))
                {
                    LoggerFactory
                        .GetInstance()
                        .Log(
                            $"{mapId} {groupId}: scene {sizes!["minContainers"]}-{sizes["maxContainers"]}, live {counts.Min()}-{counts.Max()} mean {counts.Average():0.0}, now {size.Min}-{size.Max}",
                            LogLevel.Info
                        );
                }

                sizes!["minContainers"] = size.Min;
                sizes["maxContainers"] = size.Max;
            }

            // Keep whatever the file ended with, some end without a newline
            result[mapId] = statics.ToJsonString(_writeOptions) + text[text.TrimEnd('\r', '\n').Length..];
        }

        return result;
    }

    // The server draws a whole number between min and max, so pick the range inside what live spawned whose middle is
    // nearest the live mean, then whose width is nearest the middle 90 percent of raids
    private static GroupSize Size(List<int> counts)
    {
        var mean = counts.Average();
        var width = Percentile(counts, 0.95) - Percentile(counts, 0.05);
        var best = new GroupSize(counts.Min(), counts.Min());
        var bestMiddle = double.MaxValue;
        var bestWidth = double.MaxValue;
        for (var min = counts.Min(); min <= counts.Max(); min++)
        {
            for (var max = min; max <= counts.Max(); max++)
            {
                var middle = Math.Abs((min + max) / 2d - mean);
                var widthGap = Math.Abs(max - min - width);
                if (middle < bestMiddle || (middle == bestMiddle && widthGap < bestWidth))
                {
                    best = new GroupSize(min, max);
                    bestMiddle = middle;
                    bestWidth = widthGap;
                }
            }
        }

        return best;
    }

    private static int Percentile(List<int> counts, double share)
    {
        var ordered = counts.Order().ToList();
        return ordered[(int)Math.Round(share * (ordered.Count - 1))];
    }

    private record GroupSize(int Min, int Max);
}
