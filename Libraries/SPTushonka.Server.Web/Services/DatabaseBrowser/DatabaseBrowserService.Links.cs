using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Web.Models.Database;

namespace SPTarkov.Server.Web.Services.DatabaseBrowser;

public partial class DatabaseBrowserService
{
    private const string LinkIndexKey = "links";
    private const string RelationIndexKey = "relations";

    /// <summary>
    ///     Find the record an id belongs to
    /// </summary>
    /// <param name="id">Id of any record in the database</param>
    /// <returns>Link to the record, null when the id is unknown</returns>
    public DatabaseLink? Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return GetLookup(LinkIndexKey, BuildLinkIndex).GetValueOrDefault(id);
    }

    /// <summary>
    ///     Find records whose name contains the text or whose id starts with it
    /// </summary>
    /// <param name="text">Text to look for</param>
    /// <param name="tableId">Table to search, null for all of them</param>
    /// <param name="limit">Most results to return</param>
    /// <returns>Links, with names that start with the text first</returns>
    public IReadOnlyList<DatabaseLink> Search(string? text, string? tableId, int limit)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var query = text.Trim();
        return GetLookup(LinkIndexKey, BuildLinkIndex)
            .Values.Where(link => tableId is null || link.TableId == tableId)
            .Where(link =>
                link.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || link.RowId.StartsWith(query, StringComparison.OrdinalIgnoreCase)
            )
            .OrderBy(link => link.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(link => link.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    ///     Find records that refer to a row, such as the quests that ask for an item or the traders that sell it
    /// </summary>
    /// <param name="rowId">Id of the row</param>
    /// <returns>One entry per reference</returns>
    public IReadOnlyList<DatabaseRelation> GetRelations(string rowId)
    {
        return GetLookup(RelationIndexKey, BuildRelationIndex).GetValueOrDefault(rowId) ?? [];
    }

    private string GetName(string? id)
    {
        return Resolve(id)?.Title ?? id ?? string.Empty;
    }

    private T GetLookup<T>(string key, Func<T> build)
        where T : class
    {
        return (T)_state.Lookups.GetOrAdd(key, _ => new Lazy<object>(build)).Value;
    }

    private Dictionary<string, DatabaseLink> BuildLinkIndex()
    {
        var locale = GetLocale();
        var index = new Dictionary<string, DatabaseLink>(StringComparer.Ordinal);

        void Add(string tableId, string id, string title)
        {
            index.TryAdd(id, new DatabaseLink(tableId, id, title));
        }

        foreach (var item in templateTable.Items.Values)
        {
            Add(ItemsTableId, item.Id.ToString(), GetItemTitle(item, locale));
        }

        foreach (var quest in templateTable.Quests.Values)
        {
            Add(QuestsTableId, quest.Id.ToString(), GetQuestTitle(quest, locale));
        }

        foreach (var trader in tradersTable.Values)
        {
            Add(TradersTableId, trader.Base.Id.ToString(), GetTraderName(trader, locale));
        }

        foreach (var achievement in templateTable.CustomAchievements)
        {
            Add(CustomAchievementsTableId, achievement.Id.ToString(), GetAchievementTitle(achievement, locale));
        }

        foreach (var achievement in templateTable.Achievements)
        {
            Add(AchievementsTableId, achievement.Id.ToString(), GetAchievementTitle(achievement, locale));
        }

        foreach (var (id, customization) in templateTable.Customization)
        {
            Add(CustomizationTableId, id.ToString(), GetCustomizationName(id.ToString(), customization, locale));
        }

        foreach (var category in templateTable.Handbook.Categories ?? [])
        {
            Add(HandbookTableId, category.Id.ToString(), GetLocaleValue(locale, category.Id.ToString(), category.Id.ToString()));
        }

        foreach (var area in GetHideoutAreas())
        {
            Add(HideoutAreasTableId, area.Id.ToString(), GetAreaName(area.Type, locale));
        }

        foreach (var production in hideoutTable.Production.Recipes ?? [])
        {
            var endProduct = templateTable.Items.GetValueOrDefault(production.EndProduct);
            var title = endProduct is null ? production.EndProduct.ToString() : GetItemTitle(endProduct, locale);
            Add(HideoutCraftsTableId, production.Id.ToString(), title);
        }

        foreach (var location in GetLocations())
        {
            Add(LocationsTableId, location.IdField.ToString(), GetLocationName(location, locale));
        }

        var prestigeLevel = 1;
        foreach (var prestige in templateTable.Prestige.Elements)
        {
            Add(PrestigeTableId, prestige.Id, $"Prestige {prestigeLevel++}");
        }

        return index;
    }

    private Dictionary<string, List<DatabaseRelation>> BuildRelationIndex()
    {
        var locale = GetLocale();
        var relations = new Dictionary<string, List<DatabaseRelation>>(StringComparer.Ordinal);

        void Add(string? targetId, string group, DatabaseLink link, string? detail = null)
        {
            if (string.IsNullOrWhiteSpace(targetId))
            {
                return;
            }

            if (!relations.TryGetValue(targetId, out var list))
            {
                list = [];
                relations[targetId] = list;
            }

            var relation = new DatabaseRelation(group, link, detail);
            if (!list.Contains(relation))
            {
                list.Add(relation);
            }
        }

        DatabaseLink LinkTo(string tableId, string id)
        {
            return Resolve(id) ?? new DatabaseLink(tableId, id, id);
        }

        foreach (var item in templateTable.Items.Values)
        {
            if (!item.Parent.IsEmpty)
            {
                Add(item.Parent.ToString(), "Child templates", LinkTo(ItemsTableId, item.Id.ToString()));
            }
        }

        foreach (var quest in templateTable.Quests.Values)
        {
            var link = LinkTo(QuestsTableId, quest.Id.ToString());
            Add(quest.TraderId.ToString(), "Quests", link, quest.Type.ToString());
            Add(quest.Location, "Quests", link, quest.Type.ToString());

            foreach (var condition in quest.Conditions.AvailableForFinish ?? [])
            {
                foreach (var target in GetConditionTargets(condition))
                {
                    Add(target, "Quest objectives", link, condition.ConditionType);
                }
            }

            foreach (var condition in quest.Conditions.AvailableForStart ?? [])
            {
                if (condition.ConditionType == "Quest")
                {
                    foreach (var target in GetConditionTargets(condition))
                    {
                        Add(target, "Unlocks quests", link, GetQuestStatusesLabel(condition));
                    }
                }
            }

            foreach (var (group, rewards) in quest.Rewards ?? [])
            {
                foreach (var reward in rewards)
                {
                    AddRewardRelation(reward, "Quest", link, group);
                }
            }
        }

        foreach (var achievement in templateTable.Achievements.Concat(templateTable.CustomAchievements))
        {
            var link = LinkTo(AchievementsTableId, achievement.Id.ToString());
            foreach (var reward in achievement.Rewards ?? [])
            {
                AddRewardRelation(reward, "Achievement", link, null);
            }
        }

        var prestigeLevel = 1;
        foreach (var prestige in templateTable.Prestige.Elements)
        {
            var link = LinkTo(PrestigeTableId, prestige.Id);
            var detail = $"Prestige {prestigeLevel++}";

            foreach (var condition in prestige.Conditions ?? [])
            {
                foreach (var target in GetConditionTargets(condition))
                {
                    Add(target, "Prestige requirements", link, detail);
                }
            }

            foreach (var reward in prestige.Rewards ?? [])
            {
                AddRewardRelation(reward, "Prestige", link, detail);
            }
        }

        foreach (var trader in tradersTable.Values)
        {
            var link = LinkTo(TradersTableId, trader.Base.Id.ToString());
            var assort = trader.Assort;
            if (assort?.Items is null)
            {
                continue;
            }

            foreach (var item in assort.Items.Where(item => item.ParentId == "hideout"))
            {
                var loyalty = assort.LoyalLevelItems?.GetValueOrDefault(item.Id);
                Add(item.Template.ToString(), "Sold by", link, loyalty is null ? null : $"LL{loyalty}");

                foreach (var scheme in assort.BarterScheme?.GetValueOrDefault(item.Id) ?? [])
                {
                    if (scheme.All(requirement => IsMoney(requirement.Template)))
                    {
                        continue;
                    }

                    foreach (var requirement in scheme)
                    {
                        Add(requirement.Template.ToString(), "Barter cost", link, $"for {GetName(item.Template.ToString())}");
                    }
                }
            }
        }

        var areaIdsByType = GetAreaIdsByType();

        foreach (var area in GetHideoutAreas())
        {
            var link = LinkTo(HideoutAreasTableId, area.Id.ToString());

            foreach (var (stageName, stage) in area.Stages ?? [])
            {
                foreach (var requirement in stage.Requirements ?? [])
                {
                    var detail = $"Level {stageName}";
                    switch (requirement.Type)
                    {
                        case "Item":
                        case "Tool":
                            Add(requirement.TemplateId.ToString(), "Hideout upgrades", link, detail);
                            break;
                        case "Area" when requirement.AreaType is not null:
                            Add(areaIdsByType.GetValueOrDefault(requirement.AreaType.Value), "Unlocks upgrades", link, detail);
                            break;
                        case "TraderLoyalty":
                            Add(requirement.TraderId.ToString(), "Hideout upgrades", link, detail);
                            break;
                    }
                }
            }
        }

        foreach (var production in hideoutTable.Production.Recipes ?? [])
        {
            var link = LinkTo(HideoutCraftsTableId, production.Id.ToString());
            var areaName = GetAreaName(production.AreaType, locale);

            Add(production.EndProduct.ToString(), "Crafted in", link, areaName);

            if (production.AreaType is not null)
            {
                Add(areaIdsByType.GetValueOrDefault((int)production.AreaType.Value), "Crafts", link);
            }

            foreach (var requirement in production.Requirements ?? [])
            {
                switch (requirement.Type)
                {
                    case "Item":
                        Add(requirement.TemplateId?.ToString(), "Craft ingredient", link, areaName);
                        break;
                    case "Tool":
                        Add(requirement.TemplateId?.ToString(), "Craft tool", link, areaName);
                        break;
                    case "QuestComplete":
                        Add(requirement.QuestId?.ToString(), "Unlocks crafts", link, areaName);
                        break;
                }
            }
        }

        foreach (var (id, preset) in globalTable.ItemPresets)
        {
            var link = new DatabaseLink(GlobalsTableId, $"ItemPresets.{id}", GetNonEmptyValue(preset.Name, id.ToString()));
            Add(preset.Encyclopedia?.ToString() ?? preset.Items?.FirstOrDefault()?.Template.ToString(), "Item presets", link);
        }

        return relations;

        void AddRewardRelation(Reward reward, string source, DatabaseLink link, string? detail)
        {
            var itemTemplate = reward.Items?.FirstOrDefault()?.Template.ToString();

            switch (reward.Type)
            {
                case RewardType.Item:
                    Add(itemTemplate, $"{source} rewards", link, detail);
                    break;
                case RewardType.AssortmentUnlock:
                    Add(itemTemplate, $"{source} assort unlocks", link, detail);
                    break;
                case RewardType.ProductionScheme:
                    Add(itemTemplate, $"{source} craft unlocks", link, detail);
                    break;
                case RewardType.TraderUnlock:
                case RewardType.Achievement:
                case RewardType.CustomizationDirect:
                case RewardType.CustomizationOffer:
                case RewardType.Pockets:
                    Add(reward.Target, $"{source} rewards", link, detail);
                    break;
            }
        }
    }

    private bool IsMoney(MongoId templateId)
    {
        return templateTable.Items.GetValueOrDefault(templateId)?.Parent == BaseClasses.MONEY;
    }

    private IEnumerable<HideoutArea> GetHideoutAreas()
    {
        return hideoutTable.Areas.Concat(hideoutTable.CustomAreas ?? []);
    }

    private Dictionary<int, string> GetAreaIdsByType()
    {
        var areaIds = new Dictionary<int, string>();
        foreach (var area in GetHideoutAreas())
        {
            if (area.Type is not null)
            {
                areaIds.TryAdd((int)area.Type.Value, area.Id.ToString());
            }
        }

        return areaIds;
    }

    private IEnumerable<LocationBase> GetLocations()
    {
        return locationTable
            .GetDictionary()
            .Values.Where(location => location?.Base is not null)
            .Select(location => location.Base)
            .GroupBy(location => location.IdField)
            .Select(group => group.First());
    }

    private static List<string> GetConditionTargets(QuestCondition condition)
    {
        if (condition.Target is null)
        {
            return [];
        }

        if (condition.Target.IsItem)
        {
            return string.IsNullOrWhiteSpace(condition.Target.Item) ? [] : [condition.Target.Item];
        }

        return condition.Target.List ?? [];
    }

    private static string GetItemTitle(TemplateItem item, Dictionary<string, string> locale)
    {
        var id = item.Id.ToString();
        return GetLocaleValue(locale, $"{id} Name", GetNonEmptyValue(item.Properties?.Name, item.Name ?? id));
    }

    private static string GetTraderName(Trader trader, Dictionary<string, string> locale)
    {
        var id = trader.Base.Id.ToString();
        return GetLocaleValue(locale, $"{id} Nickname", GetNonEmptyValue(trader.Base.Nickname, GetNonEmptyValue(trader.Base.Name, id)));
    }

    private static string GetAchievementTitle(Achievement achievement, Dictionary<string, string> locale)
    {
        var id = achievement.Id.ToString();
        return GetLocaleValue(locale, $"{id} name", id);
    }

    private static string GetAreaName(HideoutAreas? type, Dictionary<string, string> locale)
    {
        if (type is null)
        {
            return "Unknown area";
        }

        return GetLocaleValue(locale, $"hideout_area_{(int)type.Value}_name", type.Value.ToString());
    }

    private static string GetLocationName(LocationBase location, Dictionary<string, string> locale)
    {
        return GetLocaleValue(locale, $"{location.IdField} Name", GetNonEmptyValue(location.Name, location.Id));
    }
}
