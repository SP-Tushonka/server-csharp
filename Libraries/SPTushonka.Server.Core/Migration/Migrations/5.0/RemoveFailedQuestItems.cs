using System.Text.Json.Nodes;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Failing a quest on earlier 5.0 builds left the quest items only it asked for in the quest stash. Remove them.
/// </summary>
[Injectable]
public sealed class RemoveFailedQuestItems(
    IServiceProvider serviceProvider,
    MainStoryChapterHelper mainStoryChapterHelper,
    JsonUtil jsonUtil
) : AbstractProfileMigration
{
    public override string MigrationName
    {
        get { return "RemoveFailedQuestItems500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        if (
            !profile.TryGetObject(out var pmc, "characters", "pmc")
            || !pmc.TryGetArray(out var quests, "Quests")
            || !pmc.TryGetObject(out var inventory, "Inventory")
            || !inventory.TryGetArray(out var items, "items")
        )
        {
            return false;
        }

        // The check reads only the quest statuses and what the quest stashes hold
        inventory.TryGetValue<string>(out var questRaidItems, "questRaidItems");
        inventory.TryGetValue<string>(out var questStashItems, "questStashItems");
        var questStashContents = items
            .Where(item =>
                item.TryGetValue<string>(out var parentId, "parentId") && (parentId == questRaidItems || parentId == questStashItems)
            )
            .Select(item => item!.DeepClone())
            .ToArray();
        var questData = new PmcData
        {
            Quests = jsonUtil.Deserialize<List<QuestStatus>>(quests.ToJsonString()),
            Inventory = new BotBaseInventory
            {
                QuestRaidItems = questRaidItems is null ? null : new MongoId(questRaidItems),
                QuestStashItems = questStashItems is null ? null : new MongoId(questStashItems),
                Items = jsonUtil.Deserialize<List<Item>>(new JsonArray(questStashContents).ToJsonString()),
            },
        };

        return UnneededQuestItems(questData).Count > 0;
    }

    public override bool PostMigrate(SptProfile profile)
    {
        var pmc = profile.CharacterData?.PmcData;
        if (pmc is null)
        {
            return true;
        }

        foreach (var itemId in UnneededQuestItems(pmc))
        {
            pmc.RemoveItem(itemId, pmc.Id ?? MongoId.Empty());
        }

        return true;
    }

    private List<MongoId> UnneededQuestItems(PmcData profile)
    {
        if (profile.Quests is null || profile.Inventory?.Items is null)
        {
            return [];
        }

        // QuestHelper is resolved here because profile loading sits below it
        var questHelper = (serviceProvider.GetService(typeof(QuestHelper)) as QuestHelper)!;

        // Mr. Kerman's evidence container task hands the container out by failing and then starts again
        var failedQuests = profile
            .Quests.Where(quest => quest.Status == QuestStatusEnum.Fail && !mainStoryChapterHelper.HiddenTaskShouldRun(profile, quest.QId))
            .Select(quest => questHelper.GetQuestFromDb(quest.QId, profile))
            .OfType<Quest>()
            .ToList();

        return failedQuests.Count == 0 ? [] : questHelper.GetUnneededQuestItems(profile, failedQuests);
    }
}
