using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class QuestAssortUnlockAuditTests
{
    private TraderAssortHelper _traderAssortHelper = default!;
    private TradersTable _tradersTable = default!;
    private TemplateTable _templateTable = default!;
    private SaveServer _saveServer = default!;
    private Dictionary<string, string> _locale = default!;
    private SPTarkov.Server.Core.Models.Spt.Config.QuestConfig _questConfig = default!;
    private SPTarkov.Server.Core.Services.Server.SeasonalEventService _seasonalEventService = default!;

    [SetUp]
    public void Setup()
    {
        _traderAssortHelper = DI.GetInstance().GetService<TraderAssortHelper>();
        _tradersTable = DI.GetInstance().GetService<TradersTable>();
        _templateTable = DI.GetInstance().GetService<TemplateTable>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
        _questConfig = DI.GetInstance().GetService<SPTarkov.Server.Core.Models.Spt.Config.QuestConfig>();
        _seasonalEventService = DI.GetInstance().GetService<SPTarkov.Server.Core.Services.Server.SeasonalEventService>();
        _locale = DI.GetInstance().GetService<SPTarkov.Server.Core.Services.Locales.LocaleService>().GetLocaleDb("en");
    }

    private string Name(MongoId id)
    {
        return _locale.GetValueOrDefault($"{id} name")
            ?? _locale.GetValueOrDefault($"{id} Name")
            ?? _locale.GetValueOrDefault($"{id} Nickname")
            ?? id.ToString();
    }

    [Test]
    public void GetAssort_EveryAssortUnlockReward_ShowsItsOfferOnceTheQuestReachesThatStatus()
    {
        var checkedRewards = 0;
        var outOfSeason = 0;
        var missing = new List<string>();
        var nothingNew = new List<string>();
        foreach (var quest in _templateTable.Quests.Values)
        {
            // Nobody can reach a status of a withheld quest
            if (quest.Rewards is null || _questConfig.WithheldQuests.Contains(quest.Id))
            {
                continue;
            }

            foreach (var (status, rewards) in quest.Rewards)
            {
                var questStatus = status switch
                {
                    "Started" => QuestStatusEnum.Started,
                    "Success" => QuestStatusEnum.Success,
                    "Fail" => QuestStatusEnum.Fail,
                    _ => (QuestStatusEnum?)null,
                };
                if (questStatus is null)
                {
                    continue;
                }

                foreach (var reward in rewards)
                {
                    if (
                        reward.Type != RewardType.AssortmentUnlock
                        || reward.TraderId is null
                        || reward.Items is null
                        || reward.Items.Count == 0
                    )
                    {
                        continue;
                    }

                    checkedRewards++;
                    var traderId = new MongoId(reward.TraderId.ToString());
                    var template = reward.Items[0].Template;
                    var level = reward.LoyaltyLevel ?? 0;
                    var sessionId = AddProfile(traderId, quest.Id, questStatus.Value);
                    var assort = _traderAssortHelper.GetAssort(sessionId, traderId);
                    var shown = assort.Items.Any(item =>
                        item.ParentId == "hideout"
                        && item.Template == template
                        && assort.LoyalLevelItems.TryGetValue(item.Id, out var offerLevel)
                        && offerLevel == level
                    );
                    // A reward has to open an offer that is closed without the quest, or it unlocks nothing
                    var baseline = Baseline(traderId);
                    var opened = assort.Items.Any(item =>
                        item.ParentId == "hideout" && item.Template == template && !baseline.Contains(item.Id)
                    );
                    if (!opened && !_seasonalEventService.IsQuestOutOfSeason(quest.Id))
                    {
                        nothingNew.Add($"{Name(quest.Id)} {status}: {Name(traderId)} {Name(template)} at loyalty {level}");
                    }

                    if (!shown && _seasonalEventService.IsQuestOutOfSeason(quest.Id))
                    {
                        outOfSeason++;
                    }
                    else if (!shown)
                    {
                        var trader = _tradersTable.GetTrader(traderId)!;
                        var offers = trader
                            .Assort.Items.Where(item => item.ParentId == "hideout" && item.Template == template)
                            .Select(item =>
                            {
                                var link =
                                    trader
                                        .QuestAssort.SelectMany(links =>
                                            links
                                                .Value.Where(entry => entry.Key == item.Id)
                                                .Select(entry => $"{links.Key} of {Name(entry.Value)}")
                                        )
                                        .FirstOrDefault()
                                    ?? "no quest";
                                return $"offer {item.Id} at loyalty {trader.Assort.LoyalLevelItems.GetValueOrDefault(item.Id)} linked to {link}";
                            });
                        missing.Add(
                            $"{Name(quest.Id)} ({quest.Id}) {status}: {Name(traderId)} should sell {Name(template)} at loyalty {level}. Sold as [{string.Join("; ", offers)}]"
                        );
                    }
                }
            }
        }

        TestContext.Out.WriteLine(
            $"{checkedRewards} assort unlock rewards checked, {outOfSeason} hidden because their event is out of season, {missing.Count} show no offer"
        );
        foreach (var line in missing)
        {
            TestContext.Out.WriteLine(line);
        }

        TestContext.Out.WriteLine($"{nothingNew.Count} rewards open no offer that was closed without the quest");
        foreach (var line in nothingNew)
        {
            TestContext.Out.WriteLine(line);
        }

        Assert.That(checkedRewards, Is.GreaterThan(0));
        // The offer is linked to Biochemistry. Live sells the Money case at Therapist loyalty 4, the reward names loyalty 1
        Assert.That(
            missing.Select(line => line[..line.IndexOf(" (", StringComparison.Ordinal)]),
            Is.EquivalentTo(new[] { "Biochemistry" })
        );
    }

    [Test]
    public void QuestAssort_NoOfferIsGatedOnlyByAWithheldQuest()
    {
        var stuck = new List<string>();
        foreach (var (traderId, trader) in _tradersTable)
        {
            if (trader.QuestAssort is null || trader.Assort?.LoyalLevelItems is null)
            {
                continue;
            }

            foreach (
                var (offerId, questId) in trader.QuestAssort.Where(links => links.Key != "achievement").SelectMany(links => links.Value)
            )
            {
                var offer = trader.Assort.Items.FirstOrDefault(item => item.Id == offerId);
                if (offer is null || !_questConfig.WithheldQuests.Contains(questId))
                {
                    continue;
                }

                var level = trader.Assort.LoyalLevelItems[offerId];
                var reachable = _templateTable.Quests.Values.Any(quest =>
                    !_questConfig.WithheldQuests.Contains(quest.Id)
                    && (quest.Rewards ?? []).Values.Any(rewards =>
                        rewards.Any(reward =>
                            reward.Type == RewardType.AssortmentUnlock
                            && reward.TraderId?.ToString() == traderId.ToString()
                            && (reward.LoyaltyLevel ?? 0) == level
                            && reward.Items?.FirstOrDefault()?.Template == offer.Template
                        )
                    )
                );
                if (!reachable)
                {
                    stuck.Add($"{Name(traderId)} {Name(offer.Template)} at loyalty {level} is only unlocked by withheld {Name(questId)}");
                }
            }
        }

        Assert.That(stuck, Is.Empty);
    }

    private readonly Dictionary<MongoId, HashSet<MongoId>> _baselines = [];

    // What a trader sells at loyalty 4 to a profile with no quests
    private HashSet<MongoId> Baseline(MongoId traderId)
    {
        if (!_baselines.TryGetValue(traderId, out var baseline))
        {
            baseline = _traderAssortHelper
                .GetAssort(AddProfile(traderId, null, QuestStatusEnum.Locked), traderId)
                .Items.Select(item => item.Id)
                .ToHashSet();
            _baselines[traderId] = baseline;
        }

        return baseline;
    }

    [Test]
    [Explicit("Forcing an event changes the shared database for every later test")]
    public void GetAssort_HalloweenForced_ShowsEveryHalloweenAssortUnlock()
    {
        _seasonalEventService.ForceSeasonalEvent(SeasonalEventType.Halloween);
        var checkedRewards = 0;
        var missing = new List<string>();
        foreach (
            var quest in _templateTable.Quests.Values.Where(quest =>
                _seasonalEventService.IsQuestRelatedToEvent(quest.Id, SeasonalEventType.Halloween)
            )
        )
        {
            foreach (var (status, rewards) in quest.Rewards ?? [])
            {
                var questStatus =
                    status == "Started" ? QuestStatusEnum.Started
                    : status == "Success" ? QuestStatusEnum.Success
                    : (QuestStatusEnum?)null;
                foreach (
                    var reward in rewards.Where(reward =>
                        questStatus is not null
                        && reward.Type == RewardType.AssortmentUnlock
                        && reward.TraderId is not null
                        && reward.Items?.Count > 0
                    )
                )
                {
                    checkedRewards++;
                    var traderId = new MongoId(reward.TraderId!.ToString());
                    var assort = _traderAssortHelper.GetAssort(AddProfile(traderId, quest.Id, questStatus!.Value), traderId);
                    if (!assort.Items.Any(item => item.ParentId == "hideout" && item.Template == reward.Items![0].Template))
                    {
                        missing.Add($"{Name(quest.Id)} {status}: {Name(traderId)} {Name(reward.Items![0].Template)}");
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"{checkedRewards} Halloween assort unlock rewards checked, {missing.Count} show no offer");
        foreach (var line in missing)
        {
            TestContext.Out.WriteLine(line);
        }

        Assert.That(checkedRewards, Is.GreaterThan(0));
        Assert.That(missing, Is.Empty);
    }

    [Test]
    public void GetAssort_NoQuests_HidesEveryQuestLinkedOffer()
    {
        var shown = new List<string>();
        var linked = 0;
        foreach (var (traderId, trader) in _tradersTable)
        {
            if (trader.QuestAssort is null || trader.Assort?.LoyalLevelItems is null)
            {
                continue;
            }

            var sessionId = AddProfile(traderId, null, QuestStatusEnum.Locked);
            var visible = _traderAssortHelper.GetAssort(sessionId, traderId).Items.Select(item => item.Id).ToHashSet();
            foreach (var (status, links) in trader.QuestAssort)
            {
                foreach (var (offerId, questId) in links)
                {
                    linked++;
                    if (visible.Contains(offerId))
                    {
                        shown.Add($"{Name(traderId)} offer {offerId} ({status} of {Name(questId)})");
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"{linked} quest linked offers, {shown.Count} visible with no quest");
        foreach (var line in shown)
        {
            TestContext.Out.WriteLine(line);
        }

        Assert.That(linked, Is.GreaterThan(0));
        Assert.That(shown, Is.Empty);
    }

    private MongoId AddProfile(MongoId traderId, MongoId? questId, QuestStatusEnum status)
    {
        var sessionId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Side = "Usec", Level = 70 },
                        Quests = questId is null
                            ? []
                            :
                            [
                                new QuestStatus
                                {
                                    QId = questId.Value,
                                    StartTime = 0,
                                    Status = status,
                                    StatusTimers = [],
                                },
                            ],
                        TradersInfo = new Dictionary<MongoId, TraderInfo>
                        {
                            {
                                traderId,
                                new TraderInfo { LoyaltyLevel = 4, Unlocked = true }
                            },
                        },
                    },
                },
                SptData = new Spt(),
            }
        );
        return sessionId;
    }
}
