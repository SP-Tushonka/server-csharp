using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.Migration.Migrations._5._0;

/// <summary>
///     Since 1.0 quests give far more trader standing, loyalty levels ask for far more and every level needs more
///     experience. Move a profile from before 1.0 onto the new scale without changing its loyalty levels or its level.
/// </summary>
[Injectable]
public sealed class ConvertLegacyProgress(
    TemplateTable templateTable,
    TradersTable tradersTable,
    GlobalTable globalTable,
    IServiceProvider serviceProvider
) : AbstractProfileMigration
{
    // Experience to reach each level from the one below it, taken from the 0.16 globals
    private static readonly int[] LegacyExperienceTable =
    [
        // Levels 1 to 10
        0,
        1_000,
        3_017,
        4_415,
        5_824,
        7_221,
        8_546,
        9_913,
        11_268,
        12_519,
        // Levels 11 to 20
        13_840,
        15_150,
        19_168,
        22_793,
        26_465,
        30_278,
        33_777,
        37_172,
        40_118,
        43_267,
        // Levels 21 to 30
        45_898,
        48_795,
        51_922,
        55_530,
        61_170,
        70_189,
        76_189,
        82_228,
        88_304,
        94_420,
        // Levels 31 to 40
        100_573,
        106_766,
        116_525,
        126_345,
        136_228,
        153_132,
        163_614,
        174_161,
        184_773,
        195_448,
        // Levels 41 to 50
        206_188,
        216_994,
        231_681,
        246_457,
        261_322,
        288_833,
        304_559,
        320_377,
        336_290,
        352_294,
        // Levels 51 to 60
        368_392,
        384_583,
        406_356,
        428_255,
        450_283,
        472_435,
        494_715,
        517_122,
        539_655,
        572_128,
        // Levels 61 to 70
        635_485,
        681_546,
        735_924,
        797_342,
        888_812,
        1_010_599,
        1_237_655,
        1_690_758,
        2_371_894,
        3_000_000,
        // Levels 71 to 79
        3_600_000,
        4_200_000,
        4_800_000,
        5_400_000,
        6_000_000,
        6_600_000,
        7_200_000,
        8_400_000,
        12_000_000,
    ];

    public override string MigrationName
    {
        get { return "ConvertLegacyProgress500"; }
    }

    public override bool CanMigrate(JsonObject profile, IEnumerable<IProfileMigration> previouslyRanMigrations)
    {
        // Earlier 5.0 builds also left the tutorial flag unset, but only their profiles have the storyline trader.
        // A converted profile looks the same as before, so only the migration record stops a second conversion.
        return profile["spt"]?["tutorialCompleted"] is null
            && profile["spt"]?["migrations"]?[MigrationName] is null
            && profile.TryGetObject(out var traders, "characters", "pmc", "TradersInfo")
            && traders[Traders.STORYLINE.ToString()] is null;
    }

    public override bool PostMigrate(SptProfile profile)
    {
        var pmc = profile.CharacterData?.PmcData;
        if (pmc?.TradersInfo is null)
        {
            return true;
        }

        ConvertExperience(pmc);
        ConvertStanding(pmc);

        return true;
    }

    /// <summary>
    ///     Move experience onto the current table, keeping the level and how far the profile is into it
    /// </summary>
    /// <param name="pmc">Profile from before 1.0</param>
    public void ConvertExperience(PmcData pmc)
    {
        var experience = pmc.Info?.Experience;
        if (experience is null)
        {
            return;
        }

        var currentTable = globalTable.Configuration.Exp.Level.ExperienceTable;
        long legacyLevelStart = 0;
        long currentLevelStart = 0;
        for (var level = 1; level < LegacyExperienceTable.Length && level < currentTable.Length; level++)
        {
            // The entry after a level is the experience it takes to get out of it
            var legacyLevelLength = LegacyExperienceTable[level];
            var currentLevelLength = currentTable[level].Experience;
            if (experience < legacyLevelStart + legacyLevelLength)
            {
                var progress = (double)(experience.Value - legacyLevelStart) / legacyLevelLength;
                pmc.Info!.Experience = (int)Math.Round(currentLevelStart + progress * currentLevelLength);
                return;
            }

            legacyLevelStart += legacyLevelLength;
            currentLevelStart += currentLevelLength;
        }

        // The top level has no next level to measure progress against
        pmc.Info!.Experience = (int)Math.Round((double)experience.Value * currentLevelStart / legacyLevelStart);
    }

    /// <summary>
    ///     Replace the standing each completed or failed quest gave before 1.0 with what it gives now, then update the
    ///     loyalty levels
    /// </summary>
    /// <param name="pmc">Profile from before 1.0, with its experience already converted</param>
    public void ConvertStanding(PmcData pmc)
    {
        foreach (var quest in pmc.Quests ?? [])
        {
            var rewardKey = quest.Status switch
            {
                QuestStatusEnum.Success => nameof(QuestStatusEnum.Success),
                QuestStatusEnum.Fail or QuestStatusEnum.FailRestartable => nameof(QuestStatusEnum.Fail),
                _ => null,
            };

            // A quest missing from the old rewards was done on 5.0 and already gave the new standing
            if (
                rewardKey is null
                || !LegacyQuestStanding.Success.ContainsKey(quest.QId)
                || !templateTable.Quests.TryGetValue(quest.QId, out var template)
            )
            {
                continue;
            }

            var legacyRewards = rewardKey == nameof(QuestStatusEnum.Success) ? LegacyQuestStanding.Success : LegacyQuestStanding.Fail;
            foreach (var reward in legacyRewards.GetValueOrDefault(quest.QId, []))
            {
                AddStanding(pmc, reward.Trader, -reward.Value);
            }

            foreach (var reward in template.Rewards?.GetValueOrDefault(rewardKey) ?? [])
            {
                if (reward.Type == RewardType.TraderStanding && reward.Target is not null && MongoId.IsValidMongoId(reward.Target))
                {
                    AddStanding(pmc, reward.Target, reward.Value ?? 0);
                }
            }
        }

        // Loyalty levels only update after a trade, which would leave them on the old requirements until then.
        // LevelUp also works out the player level from experience, which the loyalty requirements check.
        var traderHelper = serviceProvider.GetRequiredService<TraderHelper>();
        foreach (var traderId in pmc.TradersInfo!.Keys.Where(tradersTable.ContainsKey).ToList())
        {
            traderHelper.LevelUp(traderId, pmc);
        }
    }

    private static void AddStanding(PmcData pmc, MongoId traderId, double value)
    {
        if (pmc.TradersInfo!.TryGetValue(traderId, out var traderInfo))
        {
            traderInfo.Standing = (traderInfo.Standing ?? 0) + value;
        }
    }
}
