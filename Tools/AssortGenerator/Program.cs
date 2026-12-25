using System.Text.RegularExpressions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.BattlePass;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Path = System.IO.Path;

namespace AssortGenerator;

// Builds traders/<id>/assort.json and questassort.json from getTraderAssort dumps in the dumper's
// format. Season pass offers are removed from the base assort and their real prices are kept for
// the server to append per profile once the reward is claimed.
public static class Program
{
    private static readonly JsonUtil Json = new([new SptJsonConverterRegistrator()]);
    private static readonly Regex DumpName = new(@"getTraderAssort\.([0-9a-f]{24})_(\d+)\.json$", RegexOptions.Compiled);
    private static readonly MongoId Fence = new("579dc571d53a0658a154fbec");

    private static readonly Dictionary<CurrencyType, MongoId> CurrencyTpl = new()
    {
        [CurrencyType.RUB] = Money.ROUBLES,
        [CurrencyType.USD] = Money.DOLLARS,
        [CurrencyType.EUR] = Money.EUROS,
        [CurrencyType.GP] = Money.GP,
    };

    private static Dictionary<MongoId, double> _handbookPrices;
    private static Dictionary<MongoId, List<Item>> _presets;

    public static void Main()
    {
        var input = Path.Combine(Directory.GetCurrentDirectory(), "input");
        var output = Path.Combine(Directory.GetCurrentDirectory(), "output");
        Directory.CreateDirectory(input);

        var database = ServerDatabase();
        var quests = Json.DeserializeFromFile<Dictionary<MongoId, Quest>>(Path.Combine(database, "templates", "quests.json"));
        var achievements = Json.DeserializeFromFile<List<Achievement>>(Path.Combine(database, "templates", "achievements.json"));
        var pass = Json.DeserializeFromFile<BattlePassActiveResponse>(Path.Combine(database, "season", "battlePass.json"));
        var handbook = Json.DeserializeFromFile<HandbookBase>(Path.Combine(database, "templates", "handbook.json"));
        _handbookPrices = handbook.Items.ToDictionary(item => item.Id, item => item.Price ?? 0);
        var globals = Json.DeserializeFromFile<GlobalTable>(Path.Combine(database, "globals.json"));
        _presets = globals
            .ItemPresets.Values.GroupBy(preset => preset.Items[0].Template)
            .ToDictionary(group => group.Key, group => group.First().Items);

        var dumpsByTrader = Directory
            .GetFiles(input, "*.json")
            .Select(path => (Path: path, Match: DumpName.Match(path)))
            .Where(entry => entry.Match.Success)
            .GroupBy(entry => new MongoId(entry.Match.Groups[1].Value));

        var passRewards = (pass.BattlePasses ?? [])
            .SelectMany(entry => entry.Pages ?? [])
            .SelectMany(page => page.Rewards ?? [])
            .SelectMany(cell => (cell.Rewards ?? []).Select(reward => (Cell: cell, Reward: reward)))
            .Where(entry => entry.Reward.Type == RewardType.AssortmentUnlock)
            .ToList();
        var passOffers = new Dictionary<MongoId, BattlePassAssortOffer>();

        foreach (var group in dumpsByTrader)
        {
            var traderId = group.Key;
            if (traderId == Fence)
            {
                continue;
            }

            var baseJson = Path.Combine(database, "traders", traderId, "base.json");
            var trader = File.Exists(baseJson) ? Json.DeserializeFromFile<TraderBase>(baseJson) : null;
            var currency = CurrencyTpl[trader?.Currency ?? CurrencyType.RUB];

            var ordered = group.OrderBy(entry => long.Parse(entry.Match.Groups[2].Value)).Select(entry => entry.Path).ToList();
            var history = new OfferHistory();
            var assort = Merge(ordered, history);
            Console.WriteLine(
                $"{trader?.Nickname ?? traderId}: {ordered.Count} dumps, {assort.Items.Count(item => item.ParentId == "hideout")} offers"
            );

            StripSeasonPassOffers(assort, traderId, passRewards, passOffers);
            var questAssort = BuildQuestAssort(assort, traderId, quests, achievements, currency, history);

            var traderOutput = Path.Combine(output, "traders", traderId);
            Directory.CreateDirectory(traderOutput);
            File.WriteAllText(Path.Combine(traderOutput, "assort.json"), Json.Serialize(assort, true));
            File.WriteAllText(Path.Combine(traderOutput, "questassort.json"), Json.Serialize(questAssort, true));
        }

        var seasonOutput = Path.Combine(output, "season");
        Directory.CreateDirectory(seasonOutput);
        File.WriteAllText(Path.Combine(seasonOutput, "battlePassAssort.json"), Json.Serialize(passOffers, true));
        Console.WriteLine($"season pass offers with real prices: {passOffers.Count} of {passRewards.Count}");
    }

    // The newest dump wins for every id, older dumps only add offers the newer profile did not see
    private static TraderAssort Merge(List<string> paths, OfferHistory history)
    {
        var soldKeys = new Dictionary<MongoId, string>();
        var lockedIds = new HashSet<MongoId>();
        var items = new Dictionary<MongoId, Item>();
        var barter = new Dictionary<MongoId, List<List<BarterScheme>>>();
        var loyalty = new Dictionary<MongoId, int>();
        foreach (var path in paths)
        {
            var dump = Json.DeserializeFromFile<TraderAssort>(path);
            var captured = long.Parse(DumpName.Match(path).Groups[2].Value);
            var dumpItems = dump.Items.ToDictionary(item => item.Id);
            foreach (var root in dump.Items.Where(item => item.ParentId == "hideout"))
            {
                var key = SoldKey(dumpItems, dump.LoyalLevelItems, dump.BarterScheme, root);
                soldKeys[root.Id] = key;
                history.FirstSeen.TryAdd(key, captured);
            }

            lockedIds.UnionWith(LockedOffers(dump));

            DropRekeyedOffers(items, barter, loyalty, dump);
            foreach (var item in dump.Items)
            {
                items[item.Id] = item;
            }

            foreach (var (id, scheme) in dump.BarterScheme)
            {
                barter[id] = scheme;
            }

            foreach (var (id, level) in dump.LoyalLevelItems)
            {
                loyalty[id] = level;
            }
        }

        // Only a profile that unlocked the offer shows what a locked id sells
        history.Locked.UnionWith(lockedIds.Where(soldKeys.ContainsKey).Select(id => soldKeys[id]));

        var roots = items.Values.Where(item => item.ParentId == "hideout").ToList();
        var kept = new List<Item>();
        foreach (var root in roots)
        {
            if (!barter.ContainsKey(root.Id) || !loyalty.ContainsKey(root.Id))
            {
                Console.WriteLine($"  offer {root.Id} ({root.Template}) has no price or loyalty level, dropped");
                continue;
            }

            if (root.Upd is not null)
            {
                root.Upd.BuyRestrictionCurrent = 0;
            }

            kept.Add(root);
            kept.AddRange(Children(items, root.Id));
        }

        var keptRoots = kept.Where(item => item.ParentId == "hideout").Select(item => item.Id).ToHashSet();
        return new TraderAssort
        {
            Items = kept,
            BarterScheme = barter.Where(entry => keptRoots.Contains(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value),
            LoyalLevelItems = loyalty.Where(entry => keptRoots.Contains(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value),
        };
    }

    // A dump lists the level of an offer the profile has not unlocked but not its items. Offers above the
    // profile's loyalty level look the same, so only levels the dump sells something at count.
    private static IEnumerable<MongoId> LockedOffers(TraderAssort dump)
    {
        var sold = dump.Items.Where(item => item.ParentId == "hideout").Select(item => item.Id).ToHashSet();
        var levels = dump.LoyalLevelItems.Where(entry => sold.Contains(entry.Key)).Select(entry => entry.Value).ToHashSet();

        return dump.LoyalLevelItems.Where(entry => !sold.Contains(entry.Key) && levels.Contains(entry.Value)).Select(entry => entry.Key);
    }

    // A client update re-keys every offer (1.2 did), so an older offer the newer dump carries under a new id is dropped
    private static void DropRekeyedOffers(
        Dictionary<MongoId, Item> items,
        Dictionary<MongoId, List<List<BarterScheme>>> barter,
        Dictionary<MongoId, int> loyalty,
        TraderAssort dump
    )
    {
        var dumpItems = dump.Items.ToDictionary(item => item.Id);
        var incoming = dump
            .Items.Where(item => item.ParentId == "hideout")
            .Select(root => OfferKey(dumpItems, dump.LoyalLevelItems, root))
            .ToHashSet();

        var stale = items
            .Values.Where(item => item.ParentId == "hideout" && !dumpItems.ContainsKey(item.Id))
            .Where(root => incoming.Contains(OfferKey(items, loyalty, root)))
            .ToList();
        foreach (var root in stale)
        {
            foreach (var child in Children(items, root.Id))
            {
                items.Remove(child.Id);
            }

            items.Remove(root.Id);
            barter.Remove(root.Id);
            loyalty.Remove(root.Id);
        }
    }

    // Price and buy limit are left out because an update can change both or turn a barter into a cash offer
    private static string OfferKey(Dictionary<MongoId, Item> items, Dictionary<MongoId, int> loyalty, Item root)
    {
        var level = loyalty.TryGetValue(root.Id, out var value) ? value : 0;

        return $"{root.Template}/{level}/{PartsKey(items, root.Id)}";
    }

    private static string PartsKey(Dictionary<MongoId, Item> items, MongoId rootId)
    {
        return string.Join(",", Children(items, rootId).Select(child => $"{child.SlotId}:{child.Template}").Order());
    }

    // A trader can sell one item at one level for cash and as a barter, so the payment items tell those offers apart
    private static string SoldKey(
        Dictionary<MongoId, Item> items,
        Dictionary<MongoId, int> loyalty,
        Dictionary<MongoId, List<List<BarterScheme>>> barter,
        Item root
    )
    {
        var payment = barter.TryGetValue(root.Id, out var schemes)
            ? string.Join(",", schemes.SelectMany(scheme => scheme).Select(entry => entry.Template.ToString()).Order())
            : "";

        return $"{OfferKey(items, loyalty, root)}/{payment}";
    }

    private static List<Item> Children(Dictionary<MongoId, Item> items, MongoId parentId)
    {
        var result = new List<Item>();
        var parent = parentId.ToString();
        foreach (var child in items.Values.Where(item => item.ParentId == parent))
        {
            result.Add(child);
            result.AddRange(Children(items, child.Id));
        }

        return result;
    }

    // A profile that claimed a pass reward shows it as a normal offer. Those are removed from the
    // base assort and their price is remembered for the per profile injection on the server.
    private static void StripSeasonPassOffers(
        TraderAssort assort,
        MongoId traderId,
        List<(BattlePassPageReward Cell, Reward Reward)> passRewards,
        Dictionary<MongoId, BattlePassAssortOffer> passOffers
    )
    {
        foreach (var (_, reward) in passRewards.Where(entry => entry.Reward.TraderId?.ToString() == traderId))
        {
            var match = FindOffer(assort, reward);
            if (match is null)
            {
                continue;
            }

            passOffers[reward.Id] = new BattlePassAssortOffer
            {
                RewardId = reward.Id,
                BarterScheme = assort.BarterScheme[match.Id],
                LoyaltyLevel = assort.LoyalLevelItems[match.Id],
            };
            Remove(assort, match.Id);
            Console.WriteLine($"  season pass offer {reward.Target} ({match.Template}) removed, price kept");
        }
    }

    private static Dictionary<string, Dictionary<MongoId, MongoId>> BuildQuestAssort(
        TraderAssort assort,
        MongoId traderId,
        Dictionary<MongoId, Quest> quests,
        List<Achievement> achievements,
        MongoId currency,
        OfferHistory history
    )
    {
        var questAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
        {
            ["started"] = [],
            ["success"] = [],
            ["fail"] = [],
            ["achievement"] = [],
        };

        var withheld = WithheldQuests();
        foreach (var (questId, quest) in quests)
        {
            foreach (var (state, rewards) in quest.Rewards ?? [])
            {
                if (!questAssort.TryGetValue(state.ToLowerInvariant(), out var bucket))
                {
                    continue;
                }

                foreach (
                    var reward in rewards.Where(entry =>
                        entry.Type == RewardType.AssortmentUnlock && entry.TraderId?.ToString() == traderId
                    )
                )
                {
                    // Nobody can finish a withheld quest, so an offer locked behind it would never be sold
                    if (withheld.Contains(questId))
                    {
                        if (!RewardedByAnotherQuest(quests, withheld, questId, reward))
                        {
                            Console.WriteLine(
                                $"  offer {reward.Items?.FirstOrDefault()?.Template} is only rewarded by withheld quest {questId}, left ungated"
                            );
                        }

                        continue;
                    }

                    Assign(assort, questAssort, bucket, reward, questId, currency, history);
                }
            }
        }

        foreach (var achievement in achievements)
        {
            foreach (
                var reward in (achievement.Rewards ?? []).Where(entry =>
                    entry.Type == RewardType.AssortmentUnlock && entry.TraderId?.ToString() == traderId
                )
            )
            {
                Assign(assort, questAssort, questAssort["achievement"], reward, achievement.Id, currency, history);
            }
        }

        return questAssort;
    }

    private static HashSet<MongoId> WithheldQuests()
    {
        var config = Path.Combine(ServerDatabase(), "..", "configs", "quest.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(config));
        return document
            .RootElement.GetProperty("withheldQuests")
            .EnumerateArray()
            .Select(entry => new MongoId(entry.GetString()))
            .ToHashSet();
    }

    private static bool RewardedByAnotherQuest(Dictionary<MongoId, Quest> quests, HashSet<MongoId> withheld, MongoId questId, Reward reward)
    {
        var template = reward.Items?.FirstOrDefault()?.Template;
        return quests.Any(entry =>
            entry.Key != questId
            && !withheld.Contains(entry.Key)
            && (entry.Value.Rewards ?? []).Values.Any(rewards =>
                rewards.Any(other =>
                    other.Type == RewardType.AssortmentUnlock
                    && other.TraderId?.ToString() == reward.TraderId?.ToString()
                    && other.LoyaltyLevel == reward.LoyaltyLevel
                    && other.Items?.FirstOrDefault()?.Template == template
                )
            )
        );
    }

    private static void Assign(
        TraderAssort assort,
        Dictionary<string, Dictionary<MongoId, MongoId>> questAssort,
        Dictionary<MongoId, MongoId> bucket,
        Reward reward,
        MongoId unlockId,
        MongoId currency,
        OfferHistory history
    )
    {
        var taken = questAssort.Values.SelectMany(entry => entry.Keys).ToHashSet();
        var match =
            FindOffer(assort, reward, taken, OffersSoldBefore(assort, history, unlockId), history)
            ?? Inject(assort, reward, currency, unlockId);
        if (match is null)
        {
            return;
        }

        // The server keys unlocks by offer, so an offer two unlocks share stays with the first
        if (taken.Contains(match.Id))
        {
            var owner = questAssort.Values.First(entry => entry.ContainsKey(match.Id))[match.Id];
            Console.WriteLine($"  offer {match.Template} already unlocked by {owner}, {unlockId} skipped");
            return;
        }

        bucket[match.Id] = unlockId;
    }

    // Reward item ids are regenerated per dump, so offers are matched by template, tier and parts.
    // Two unlocks can share one offer, so the better match wins even when another unlock owns it.
    private static Item FindOffer(
        TraderAssort assort,
        Reward reward,
        HashSet<MongoId> taken = null,
        HashSet<MongoId> excluded = null,
        OfferHistory history = null
    )
    {
        var root = reward.Items?.FirstOrDefault(item => item.Id == reward.Target);
        if (root is null)
        {
            return null;
        }

        var items = ById(assort.Items);
        var parts = PartsKey(ById(reward.Items), root.Id);
        return assort
            .Items.Where(item => item.ParentId == "hideout" && item.Template == root.Template && excluded?.Contains(item.Id) != true)
            .OrderByDescending(item => assort.LoyalLevelItems.GetValueOrDefault(item.Id) == reward.LoyaltyLevel)
            .ThenByDescending(item => PartsKey(items, item.Id) == parts)
            .ThenByDescending(item => history?.Locked.Contains(SoldKey(items, assort.LoyalLevelItems, assort.BarterScheme, item)) == true)
            .ThenByDescending(item => taken?.Contains(item.Id) != true)
            .FirstOrDefault();
    }

    private static Dictionary<MongoId, Item> ById(IEnumerable<Item> source)
    {
        var items = new Dictionary<MongoId, Item>();
        foreach (var item in source)
        {
            items[item.Id] = item;
        }

        return items;
    }

    // An offer captured before the unlock existed is sold to everyone, so it cannot be what the unlock adds.
    // Mongo ids start with their creation time, which dates the quest or achievement.
    private static HashSet<MongoId> OffersSoldBefore(TraderAssort assort, OfferHistory history, MongoId unlockId)
    {
        var created = Convert.ToInt64(unlockId.ToString()[..8], 16);
        var items = ById(assort.Items);

        return assort
            .Items.Where(item => item.ParentId == "hideout")
            .Where(root =>
                history.FirstSeen.TryGetValue(SoldKey(items, assort.LoyalLevelItems, assort.BarterScheme, root), out var captured)
                && captured < created
            )
            .Select(root => root.Id)
            .ToHashSet();
    }

    // No captured profile had unlocked this offer, so it goes in with a handbook derived price
    private static Item Inject(TraderAssort assort, Reward reward, MongoId currency, MongoId unlockId)
    {
        var root = reward.Items?.FirstOrDefault(item => item.Id == reward.Target);
        if (root is null)
        {
            return null;
        }

        var parts = reward.Items.Where(item => item.Id != root.Id).ToList();
        // Rewards list armor without its inserts and plates
        if (parts.Count == 0 && _presets.TryGetValue(root.Template, out var preset))
        {
            parts = preset.Skip(1).Select(item => item.ParentId == preset[0].Id ? item with { ParentId = root.Id } : item).ToList();
        }

        var rate = currency == Money.ROUBLES ? 1 : Math.Max(1, _handbookPrices.GetValueOrDefault(currency));
        var price = HandbookValue(root, parts) * Markup(assort, currency, rate) / rate;

        root.ParentId = "hideout";
        root.SlotId = "hideout";
        root.Upd ??= new Upd();
        root.Upd.UnlimitedCount = true;
        root.Upd.StackObjectsCount = 999999;
        assort.Items.Add(root);
        assort.Items.AddRange(parts);
        assort.LoyalLevelItems[root.Id] = reward.LoyaltyLevel ?? 1;
        assort.BarterScheme[root.Id] =
        [
            [new BarterScheme { Template = currency, Count = currency == Money.ROUBLES ? Math.Ceiling(price) : Math.Round(price, 2) }],
        ];
        Console.WriteLine($"  offer {root.Template} for {unlockId} not in any dump, added with a handbook price");

        return root;
    }

    // Traders sell for the handbook price times a fixed markup. A few offers differ, so the median gives the markup.
    private static double Markup(TraderAssort assort, MongoId currency, double rate)
    {
        var items = ById(assort.Items);
        var markups = new List<double>();
        foreach (var root in assort.Items.Where(item => item.ParentId == "hideout"))
        {
            var payments = assort.BarterScheme[root.Id].SelectMany(scheme => scheme).ToList();
            var value = HandbookValue(root, Children(items, root.Id));
            if (payments.Count == 1 && payments[0].Template == currency && value > 0)
            {
                markups.Add((payments[0].Count ?? 0) * rate / value);
            }
        }

        markups.Sort();
        return markups.Count == 0 ? 1 : markups[markups.Count / 2];
    }

    // The stack count of the root is the trader's stock
    private static double HandbookValue(Item root, IEnumerable<Item> parts)
    {
        return _handbookPrices.GetValueOrDefault(root.Template)
            + parts.Sum(item => _handbookPrices.GetValueOrDefault(item.Template) * (item.Upd?.StackObjectsCount ?? 1));
    }

    private static void Remove(TraderAssort assort, MongoId rootId)
    {
        var ids = new HashSet<string> { rootId.ToString() };
        var added = true;
        while (added)
        {
            added = false;
            foreach (var item in assort.Items.Where(item => !ids.Contains(item.Id.ToString()) && ids.Contains(item.ParentId ?? "")))
            {
                ids.Add(item.Id.ToString());
                added = true;
            }
        }

        assort.Items.RemoveAll(item => ids.Contains(item.Id.ToString()));
        assort.BarterScheme.Remove(rootId);
        assort.LoyalLevelItems.Remove(rootId);
    }

    private static string ServerDatabase()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "Libraries", "SPTushonka.Server.Assets", "SPT_Data", "database");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new Exception($"Could not find the server database above {AppContext.BaseDirectory}");
    }

    private sealed class OfferHistory
    {
        // Capture time of the oldest dump holding each offer key
        public Dictionary<string, long> FirstSeen { get; } = [];

        // Offer keys that live kept back from a profile that had the loyalty level
        public HashSet<string> Locked { get; } = [];
    }
}
