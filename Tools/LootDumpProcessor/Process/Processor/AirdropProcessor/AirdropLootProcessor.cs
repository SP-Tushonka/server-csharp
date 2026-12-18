using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LootDumpProcessor.Logger;
using LootDumpProcessor.Model.Input;
using LootDumpProcessor.Serializers.Json;
using LootDumpProcessor.Utils;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace LootDumpProcessor.Process.Processor.AirdropProcessor;

public static class AirdropLootProcessor
{
    // The toilet paper crate only exists in SPT, so the dumps can't give its weight
    private const double CratesPerToiletPaperCrate = 1100;

    private static readonly Dictionary<MongoId, SptAirdropTypeEnum> _crateTypes = new()
    {
        [ItemTpl.LOOTCONTAINER_AIRDROP_COMMON_SUPPLY_CRATE] = SptAirdropTypeEnum.mixed,
        [ItemTpl.LOOTCONTAINER_AIRDROP_WEAPON_CRATE] = SptAirdropTypeEnum.weaponArmor,
        [ItemTpl.LOOTCONTAINER_AIRDROP_MEDICAL_CRATE] = SptAirdropTypeEnum.foodMedical,
        [ItemTpl.LOOTCONTAINER_AIRDROP_SUPPLY_CRATE] = SptAirdropTypeEnum.barter,
    };

    /// <summary>
    ///     Learn the airdrop types and their loot from the airdrop dumps
    /// </summary>
    /// <returns>airdrop.json text with the new weights and item pools, null when there are no dumps</returns>
    public static string? CreateAirdropConfig()
    {
        var cratesByType = ReadCrates();
        var total = cratesByType.Values.Sum(crates => crates.Count);
        if (total == 0)
        {
            Log($"No airdrop dumps in {LootDumpProcessorContext.AirdropInputDirectory}, skipped", LogLevel.Warning);
            return null;
        }

        var path = Path.Combine(LootDumpProcessorContext.GetConfig().ServerDataLocation!, "configs", "airdrop.json");
        var text = File.ReadAllText(path);
        var config = JsonNode.Parse(text)!;
        var weights = config["airdropTypeWeightings"]!;
        foreach (var (type, crates) in cratesByType)
        {
            weights[type.ToString()] = crates.Count;
            if (crates.Count == 0)
            {
                continue;
            }

            var pools = CreateItemPools(crates);
            config["loot"]![type.ToString()]!["itemPools"] = ToJson(pools);
            Log(
                $"{type}: {crates.Count} crates, {pools.Count} item classes, {pools.Values.Sum(pool => pool.Items.Count)} different items",
                LogLevel.Info
            );
        }

        weights[nameof(SptAirdropTypeEnum.toiletPaper)] = Math.Round(total / CratesPerToiletPaperCrate, 4);

        // The file keeps an array with one string on one line
        return Regex.Replace(ServerJson.Write(config, text), @"\[\n\s*(""[^""\n]*"")\n\s*\]", "[$1]");
    }

    // Each crate is the templates it held, keyed by item class
    private static Dictionary<SptAirdropTypeEnum, List<Dictionary<MongoId, List<MongoId>>>> ReadCrates()
    {
        var cratesByType = new Dictionary<SptAirdropTypeEnum, List<Dictionary<MongoId, List<MongoId>>>>();
        foreach (var type in _crateTypes.Values)
        {
            cratesByType[type] = [];
        }

        if (!Directory.Exists(LootDumpProcessorContext.AirdropInputDirectory))
        {
            return cratesByType;
        }

        var serializer = new NetJsonSerializer();
        foreach (var file in Directory.GetFiles(LootDumpProcessorContext.AirdropInputDirectory, "*.json").Order(StringComparer.Ordinal))
        {
            var container = serializer.Deserialize<AirdropData>(File.ReadAllText(file))!.Container;
            var crate = container[0];
            if (!_crateTypes.TryGetValue(crate.Template, out var type))
            {
                Log($"Unknown airdrop crate {crate.Template} in {file}, skipped", LogLevel.Warning);
                continue;
            }

            var contents = new Dictionary<MongoId, List<MongoId>>();
            foreach (var item in container)
            {
                // TarCoins are an account balance and never airdrop loot
                if (item.ParentId != crate.Id || item.Template == ItemTpl.MONEY_TARCOIN)
                {
                    continue;
                }

                var itemClass = LootDumpProcessorContext.GetTarkovItems().ItemClass(item.Template);
                if (itemClass is null)
                {
                    continue;
                }

                contents.TryAdd(itemClass.Value, []);
                contents[itemClass.Value].Add(item.Template);
            }

            cratesByType[type].Add(contents);
        }

        return cratesByType;
    }

    private static Dictionary<MongoId, AirdropItemPool> CreateItemPools(List<Dictionary<MongoId, List<MongoId>>> crates)
    {
        var pools = new Dictionary<MongoId, AirdropItemPool>();
        foreach (var crate in crates)
        {
            foreach (var (itemClass, templates) in crate)
            {
                pools.TryAdd(itemClass, new AirdropItemPool { Counts = [], Items = [] });
                var items = pools[itemClass].Items;
                foreach (var template in templates)
                {
                    items[template] = items.GetValueOrDefault(template) + 1;
                }
            }
        }

        foreach (var (itemClass, pool) in pools)
        {
            foreach (var crate in crates)
            {
                // A crate without the class counts as holding zero of it
                var count = crate.TryGetValue(itemClass, out var templates) ? templates.Count : 0;
                pool.Counts[count] = pool.Counts.GetValueOrDefault(count) + 1;
            }
        }

        return pools;
    }

    private static JsonObject ToJson(Dictionary<MongoId, AirdropItemPool> pools)
    {
        var result = new JsonObject();
        foreach (var (itemClass, pool) in pools.OrderByDescending(entry => entry.Value.Items.Values.Sum()))
        {
            var counts = new JsonObject();
            foreach (var (count, weight) in pool.Counts.OrderBy(entry => entry.Key))
            {
                counts[count.ToString()] = weight;
            }

            var items = new JsonObject();
            foreach (
                var (template, weight) in pool
                    .Items.OrderByDescending(entry => entry.Value)
                    .ThenBy(entry => entry.Key.ToString(), StringComparer.Ordinal)
            )
            {
                items[template.ToString()] = weight;
            }

            result[itemClass.ToString()] = new JsonObject { ["counts"] = counts, ["items"] = items };
        }

        return result;
    }

    private static void Log(string message, LogLevel level)
    {
        if (LoggerFactory.GetInstance().CanBeLogged(level))
        {
            LoggerFactory.GetInstance().Log(message, level);
        }
    }
}
