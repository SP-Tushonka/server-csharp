using System.Globalization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Web.Models.Database;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Read only summaries of profiles for the SIC profile list and overview
/// </summary>
[Injectable(InjectionType.Singleton)]
public class ProfileOverviewBuilder(
    TemplateTable templateTable,
    QuestCatalogService questCatalogService,
    QuestReachService questReachService,
    WebLocalizationService webLocalizationService
)
{
    public ProfileSummary BuildSummary(MongoId id, SptProfile profile)
    {
        var info = profile.ProfileInfo;
        var pmc = profile.CharacterData?.PmcData;
        var pmcInfo = pmc?.Info;
        var hasCharacter = !string.IsNullOrWhiteSpace(pmcInfo?.Nickname);
        var isInvalid = info?.InvalidOrUnloadableProfile == true;
        var isWiped = info?.IsWiped == true;
        var status =
            isInvalid ? L("profiles-status-invalid")
            : isWiped ? L("profiles-status-wiped")
            : hasCharacter ? L("profiles-status-ready")
            : L("profiles-status-account");

        return new ProfileSummary(
            id.ToString(),
            NonEmpty(info?.Username, L("common-unknown")),
            NonEmpty(pmcInfo?.Nickname, "n/a"),
            NonEmpty(pmcInfo?.Side, "n/a"),
            NonEmpty(info?.Edition, "n/a"),
            pmcInfo?.Level,
            pmcInfo?.Experience,
            pmc?.Inventory?.Items?.Count ?? 0,
            profile.CharacterData?.ScavData?.Info?.Level,
            hasCharacter,
            isInvalid,
            isWiped,
            status
        );
    }

    public ProfileDetails BuildDetails(ProfileSummary summary, SptProfile profile)
    {
        var info = profile.ProfileInfo;
        var pmc = profile.CharacterData?.PmcData;
        List<DatabaseDetailSection> sections =
        [
            new(
                "Account",
                [
                    new DatabaseDetailValue("Username", summary.Username),
                    new DatabaseDetailValue("Profile ID", summary.Id, true),
                    new DatabaseDetailValue("Scav ID", NonEmpty(info?.ScavengerId?.ToString(), "n/a"), true),
                    new DatabaseDetailValue("Account ID", info?.Aid?.ToString(CultureInfo.InvariantCulture) ?? "n/a", true),
                    new DatabaseDetailValue("Edition", summary.Edition),
                    new DatabaseDetailValue("Status", summary.Status),
                ]
            ),
        ];

        // Wiped and account only profiles have no character until the game creates one
        if (!summary.HasCharacter)
        {
            return new ProfileDetails(summary, sections, BuildPrestigeInfo(pmc));
        }

        sections.Add(
            new DatabaseDetailSection(
                "Character",
                [
                    new DatabaseDetailValue("PMC nickname", summary.Nickname),
                    new DatabaseDetailValue("Side", summary.Side),
                    new DatabaseDetailValue("PMC level", Number(summary.Level)),
                    new DatabaseDetailValue("PMC experience", Number(summary.Experience)),
                    new DatabaseDetailValue("Scav level", Number(summary.ScavLevel)),
                    new DatabaseDetailValue("Inventory items", Number(summary.ItemCount)),
                ]
            )
        );

        AddIfPresent(sections, BuildHideoutTimerSection(pmc));
        AddIfPresent(sections, BuildQuestSection(pmc));
        AddIfPresent(sections, BuildSkillSection(pmc));

        return new ProfileDetails(summary, sections, BuildPrestigeInfo(pmc));
    }

    private ProfilePrestigeInfo BuildPrestigeInfo(PmcData? pmc)
    {
        var elements = templateTable.Prestige?.Elements ?? [];
        var achieved = pmc?.Prestige ?? [];

        var tiers = elements
            .Select(
                (element, index) =>
                {
                    var achievedAt = achieved.GetValueOrDefault(element.Id, 0L);
                    return new ProfilePrestigeEditModel
                    {
                        Id = element.Id,
                        Label = $"Prestige {index + 1}",
                        Level = index + 1,
                        Achieved = achievedAt > 0,
                        AchievedAt = achievedAt,
                    };
                }
            )
            .ToList();

        return new ProfilePrestigeInfo(pmc?.Info?.GetPrestigeLevel(PrestigeGameModes.Pve) ?? 0, elements.Count, tiers);
    }

    private static DatabaseDetailSection? BuildHideoutTimerSection(PmcData? pmc)
    {
        if (pmc?.Hideout is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var readyCrafts = 0;
        var readyBuilds = 0;
        List<TimerEntry> crafts = [];
        List<TimerEntry> builds = [];

        foreach (var production in (pmc.Hideout.Production ?? []).Values)
        {
            if (production is null || production.Interrupted == true)
            {
                continue;
            }

            var remaining =
                production.AvailableForFinish == true || production.SptIsComplete == true
                    ? 0d
                    : GetProductionRemainingSeconds(production, now);
            if (remaining is null)
            {
                continue;
            }

            if (remaining <= 0)
            {
                readyCrafts++;
                continue;
            }

            crafts.Add(new TimerEntry(GetProductionLabel(production), remaining.Value));
        }

        foreach (var area in pmc.Hideout.Areas ?? [])
        {
            if (area.Constructing != true || area.CompleteTime is not > 0)
            {
                continue;
            }

            var remaining = area.CompleteTime.Value - now;
            if (remaining <= 0)
            {
                readyBuilds++;
                continue;
            }

            builds.Add(new TimerEntry($"{ConfigJsonLabels.Humanize(area.Type.ToString())} level {area.Level + 1}", remaining));
        }

        foreach (var (improvementId, improvement) in pmc.Hideout.Improvements ?? [])
        {
            if (improvement is null || improvement.Completed == true || improvement.ImproveCompleteTimestamp is not > 0)
            {
                continue;
            }

            var remaining = improvement.ImproveCompleteTimestamp.Value - now;
            if (remaining <= 0)
            {
                readyBuilds++;
                continue;
            }

            builds.Add(new TimerEntry($"Improvement {ShortId(improvementId.ToString())}", remaining));
        }

        List<DatabaseDetailValue> values =
        [
            new("Crafts active", crafts.Count.ToString("N0")),
            new("Crafts ready", readyCrafts.ToString("N0")),
            new("Construction active", builds.Count.ToString("N0")),
            new("Construction ready", readyBuilds.ToString("N0")),
        ];

        AddTimerValues(values, "Craft", crafts);
        AddTimerValues(values, "Build", builds);

        return new DatabaseDetailSection("Hideout timers", values);
    }

    private DatabaseDetailSection? BuildQuestSection(PmcData? pmc)
    {
        var quests = ListedQuests(pmc);
        var repeatables = pmc?.RepeatableQuests ?? [];

        if (quests.Count == 0 && repeatables.Count == 0)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<DatabaseDetailValue> values =
        [
            new("Total quests", quests.Count.ToString("N0")),
            new("Started", CountStatus(quests, QuestStatusEnum.Started)),
            new("Ready to finish", CountStatus(quests, QuestStatusEnum.AvailableForFinish)),
            new("Available to start", CountStatus(quests, QuestStatusEnum.AvailableForStart)),
            new("Completed", CountStatus(quests, QuestStatusEnum.Success)),
            new("Failed", CountStatus(quests, QuestStatusEnum.Fail, QuestStatusEnum.FailRestartable, QuestStatusEnum.MarkedAsFailed)),
            new("Locked", CountStatus(quests, QuestStatusEnum.Locked)),
            new("Waiting", CountStatus(quests, QuestStatusEnum.AvailableAfter)),
            new("Repeatables active", repeatables.Sum(group => group.ActiveQuests?.Count ?? 0).ToString("N0")),
        ];

        var nextReset = repeatables
            .Where(group => group.EndTime is > 0)
            .Select(group => group.EndTime!.Value - now)
            .Where(remaining => remaining > 0)
            .DefaultIfEmpty(0)
            .Min();
        values.Add(new DatabaseDetailValue("Repeatable reset", nextReset > 0 ? FormatTimer(nextReset) : "n/a"));

        foreach (var quest in quests.Where(quest => quest.Status == QuestStatusEnum.AvailableForFinish).Take(3))
        {
            values.Add(new DatabaseDetailValue("Ready quest", GetQuestLabel(quest.QId)));
        }

        foreach (var quest in quests.Where(quest => quest.Status == QuestStatusEnum.Started).Take(3))
        {
            values.Add(new DatabaseDetailValue("Active quest", GetQuestLabel(quest.QId)));
        }

        return new DatabaseDetailSection("Quests", values);
    }

    private static DatabaseDetailSection? BuildSkillSection(PmcData? pmc)
    {
        var skills = pmc?.Skills?.Common?.OrderByDescending(skill => skill.Progress).ToList();
        if (skills is null || skills.Count == 0)
        {
            return null;
        }

        var highest = skills[0];
        List<DatabaseDetailValue> values =
        [
            new("Highest skill", $"{ProfileLabels.Skill(highest.Id.ToString())} level {ProfileLabels.SkillLevel(highest.Progress)}"),
            new("Average level", skills.Average(skill => ProfileLabels.SkillLevel(skill.Progress)).ToString("0.#")),
            new("Elite skills", skills.Count(skill => ProfileLabels.SkillLevel(skill.Progress) >= 51).ToString("N0")),
            new("Total skill points", Number(pmc!.Skills?.Points)),
        ];

        foreach (
            var skillId in new[]
            {
                "Crafting",
                "HideoutManagement",
                "Endurance",
                "Strength",
                "Health",
                "Metabolism",
                "Attention",
                "Intellect",
            }
        )
        {
            var skill = skills.FirstOrDefault(skill => skill.Id.ToString() == skillId);
            if (skill is not null)
            {
                values.Add(new DatabaseDetailValue(ProfileLabels.Skill(skillId), FormatSkillLevel(skill)));
            }
        }

        return new DatabaseDetailSection("Skills", values);
    }

    // Counts the same quests as the quest editor
    private List<QuestStatus> ListedQuests(PmcData? pmc)
    {
        if (pmc?.Quests is null)
        {
            return [];
        }

        var reachable = questReachService.GetReachableQuests(pmc);
        List<QuestStatus> listed = [];
        foreach (var quest in pmc.Quests)
        {
            if (reachable.Contains(quest.QId) && questCatalogService.Quests.ContainsKey(quest.QId.ToString()))
            {
                listed.Add(quest);
            }
        }

        return listed;
    }

    private string GetQuestLabel(MongoId questId)
    {
        return questCatalogService.Quests[questId.ToString()].Name;
    }

    private static void AddTimerValues(List<DatabaseDetailValue> values, string labelPrefix, List<TimerEntry> timers)
    {
        var soonest = timers.OrderBy(timer => timer.RemainingSeconds).Take(3).ToList();

        for (var index = 0; index < soonest.Count; index++)
        {
            values.Add(
                new DatabaseDetailValue(
                    $"{labelPrefix} {index + 1}",
                    $"{soonest[index].Label}: {FormatTimer(soonest[index].RemainingSeconds)}"
                )
            );
        }
    }

    private static void AddIfPresent(List<DatabaseDetailSection> sections, DatabaseDetailSection? section)
    {
        if (section is not null)
        {
            sections.Add(section);
        }
    }

    private static string CountStatus(IEnumerable<QuestStatus> quests, params QuestStatusEnum[] statuses)
    {
        return quests.Count(quest => statuses.Contains(quest.Status)).ToString("N0");
    }

    private static double? GetProductionRemainingSeconds(Production production, long now)
    {
        if (production.ProductionTime is not > 0 || (production.InProgress != true && production.StartTimestamp is not > 0))
        {
            return null;
        }

        var elapsed = production.StartTimestamp is > 0 ? Math.Max(0d, now - production.StartTimestamp.Value) : 0d;
        var progress = Math.Max(Math.Max(0d, production.Progress ?? 0d), elapsed) + Math.Max(0d, production.SkipTime ?? 0d);

        return Math.Max(0d, production.ProductionTime.Value - progress);
    }

    private static string GetProductionLabel(Production production)
    {
        var recipe = ShortId(production.RecipeId.ToString());

        return production.SptIsScavCase == true ? $"Scav case {recipe}"
            : production.SptIsCultistCircle == true ? $"Cultist circle {recipe}"
            : $"Recipe {recipe}";
    }

    private static string FormatSkillLevel(CommonSkill skill)
    {
        var level = ProfileLabels.SkillLevel(skill.Progress);
        return level >= 51 ? "Level 51, elite" : $"Level {level}, {Math.Clamp(skill.Progress - (level * 100d), 0d, 100d):0.#}/100";
    }

    private static string FormatTimer(double remainingSeconds)
    {
        var duration = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0d, remainingSeconds)));

        return duration.TotalMinutes < 1 ? "under a minute"
            : duration.TotalDays >= 1 ? $"{(int)duration.TotalDays}d {duration.Hours}h left"
            : duration.TotalHours >= 1 ? $"{(int)duration.TotalHours}h {duration.Minutes}m left"
            : $"{duration.Minutes}m left";
    }

    private static string ShortId(string value)
    {
        return value.Length <= 8 ? value : value[..8];
    }

    private static string NonEmpty(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string Number(double? value)
    {
        return value is null ? "n/a" : value.Value.ToString("N0");
    }

    private string L(string key)
    {
        return webLocalizationService.GetText(key);
    }

    private sealed record TimerEntry(string Label, double RemainingSeconds);
}
