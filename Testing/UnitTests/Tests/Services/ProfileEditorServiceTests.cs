using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Servers.Ws;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class ProfileEditorServiceTests
{
    private static readonly MongoId _questId = QuestTpl.SHOOTING_CANS;

    private SaveServer _saveServer = null!;
    private ProfileHelper _profileHelper = null!;
    private ProfileEditorService _service = null!;
    private QuestCatalogService _catalog = null!;
    private MongoId _profileId;

    [SetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _saveServer = di.GetService<SaveServer>();
        _profileHelper = di.GetService<ProfileHelper>();
        _catalog = new QuestCatalogService(
            di.GetService<TemplateTable>(),
            di.GetService<TradersTable>(),
            di.GetService<ItemHelper>(),
            di.GetService<InventoryHelper>(),
            di.GetService<LocaleService>(),
            di.GetService<ImageRouterService>()
        );
        _service = new ProfileEditorService(
            _saveServer,
            _profileHelper,
            di.GetService<SptWebSocketConnectionHandler>(),
            di.GetService<ProfileActivityService>(),
            di.GetService<NotificationSendHelper>(),
            di.GetService<QuestHelper>(),
            new QuestReachService(di.GetService<TemplateTable>(), di.GetService<QuestAvailabilityHelper>(), di.GetService<QuestConfig>()),
            di.GetService<QuestVariableHelper>(),
            di.GetService<TraderHelper>(),
            di.GetService<HideoutController>(),
            di.GetService<EventOutputHolder>(),
            di.GetService<PrestigeHelper>(),
            di.GetService<RewardHelper>(),
            di.GetService<TemplateTable>(),
            di.GetService<HideoutTable>(),
            di.GetService<GlobalTable>(),
            di.GetService<TradersTable>(),
            di.GetService<LocaleService>(),
            _catalog
        );
        _profileId = AddProfile();
    }

    [TearDown]
    public void TearDown()
    {
        _saveServer.RemoveProfile(_profileId);
    }

    [Test]
    public async Task SaveEdits_KeepsProgressMadeAfterTheEditorOpened()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.PmcNickname = "Renamed";

        Pmc.Info!.Experience = _profileHelper.GetExperience(20);

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.Info.Nickname, Is.EqualTo("Renamed"));
        Assert.That(Pmc.Info.Experience, Is.EqualTo(_profileHelper.GetExperience(20)));
    }

    [Test]
    public async Task RestartingQuest_ClearsItsConditionCounters()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.Quests.Single(quest => quest.Id == _questId.ToString()).Status = QuestStatusEnum.Started;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.Quests!.Single().Status, Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(Pmc.TaskConditionCounters, Is.Empty);
    }

    [Test]
    public void EditModel_ListsQuestsTheProfileHasNotSeen()
    {
        var quests = _service.BuildEditModel(_profileId).Quests;

        Assert.That(quests.Single(quest => quest.Id == _questId.ToString()).InProfile, Is.True);
        var debut = quests.Single(quest => quest.Id == QuestTpl.DEBUT.ToString());
        Assert.That((debut.InProfile, debut.Status), Is.EqualTo((false, QuestStatusEnum.Locked)));
    }

    [Test]
    public void EditModel_ProfileWithQuestRecordedTwice_ShowsTheFirstRecord()
    {
        Pmc.Quests!.Single().Status = QuestStatusEnum.Success;
        Pmc.Quests!.Add(CreateQuest(_questId, QuestStatusEnum.Started));

        var quest = _service.BuildEditModel(_profileId).Quests.Single(quest => quest.Id == _questId.ToString());

        Assert.That((quest.InProfile, quest.Status), Is.EqualTo((true, QuestStatusEnum.Success)));
    }

    [Test]
    public async Task UndoingQuest_ClearsTheFlagItSet()
    {
        MongoId pathfinder = new("5ae449c386f7744bde357697");
        MongoId flag = new("6a4b32a22253e683e17702d8");
        Pmc.Quests!.Add(CreateQuest(pathfinder, QuestStatusEnum.Started));

        await SetStatusAsync(pathfinder, QuestStatusEnum.Success);
        Assert.That(Pmc.Variables!.GetValueOrDefault(flag), Is.EqualTo(1));

        await SetStatusAsync(pathfinder, QuestStatusEnum.Started);
        Assert.That(Pmc.Variables!.ContainsKey(flag), Is.False);
    }

    [Test]
    public async Task StoryTraders_AreHiddenAndKeptOnSave()
    {
        Pmc.TradersInfo![Traders.KERMAN] = new TraderInfo { LoyaltyLevel = 1, Standing = 0.5 };
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.Traders.Single().Standing = 1;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(original.Traders.Single().Id, Is.EqualTo(Traders.PRAPOR.ToString()));
        Assert.That(Pmc.TradersInfo[Traders.KERMAN].Standing, Is.EqualTo(0.5));
    }

    [Test]
    public void Catalog_ReadsObjectiveTexts()
    {
        foreach (var objective in _catalog.Quests[QuestTpl.DEBUT.ToString()].Objectives)
        {
            Assert.That(objective.Text, Is.Not.EqualTo(objective.Type));
        }
    }

    [Test]
    public void EditModel_LeavesOutQuestsThePlayerCannotGet()
    {
        var storyTask = new MongoId("68caba2f28ffeb58ad030255");
        Pmc.Quests!.Add(CreateQuest(storyTask, QuestStatusEnum.Started));
        Pmc.Quests.Add(CreateQuest(QuestTpl.FLINT, QuestStatusEnum.AvailableForStart));

        var quests = _service.BuildEditModel(_profileId).Quests.Select(quest => quest.Id).ToHashSet();

        Assert.That(quests, Does.Not.Contain(storyTask.ToString()), "story task");
        Assert.That(quests, Does.Not.Contain(QuestTpl.FLINT.ToString()), "withheld");
        Assert.That(quests, Does.Not.Contain(QuestTpl.SIGNAL_PART_4.ToString()), "needs a withheld quest");

        Pmc.Quests.Single(quest => quest.QId == QuestTpl.FLINT).Status = QuestStatusEnum.Success;
        quests = _service.BuildEditModel(_profileId).Quests.Select(quest => quest.Id).ToHashSet();

        Assert.That(quests, Does.Contain(QuestTpl.FLINT.ToString()), "withheld but played");
    }

    [Test]
    public async Task EditingAnObjective_AddsTheQuestWithItsCounter()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        var debut = edited.Quests.Single(quest => quest.Id == QuestTpl.DEBUT.ToString());
        var kills = _catalog.Quests[debut.Id].Objectives.First(objective => objective.Type == "CounterCreator");
        debut.Status = QuestStatusEnum.Started;
        debut.Progress[kills.Id] = 3;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.Quests!.Single(quest => quest.QId == QuestTpl.DEBUT).Status, Is.EqualTo(QuestStatusEnum.Started));
        Assert.That(Pmc.TaskConditionCounters![new MongoId(kills.Id)].Value, Is.EqualTo(3));
    }

    [Test]
    public async Task CompletingWithoutRewards_OnlySetsTheStatus()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.SendQuestRewards = false;
        edited.Quests.Single(quest => quest.Id == _questId.ToString()).Status = QuestStatusEnum.Success;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.Quests!.Single().Status, Is.EqualTo(QuestStatusEnum.Success));
        Assert.That(
            Pmc.Info!.Experience,
            Is.EqualTo(_profileHelper.GetExperience(40)),
            "no reward experience without the game's completion"
        );
    }

    [Test]
    public async Task RemovingAQuest_DropsItAndItsCounters()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.Quests.Single(quest => quest.Id == _questId.ToString()).Removed = true;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.Quests, Is.Empty);
        Assert.That(Pmc.TaskConditionCounters, Is.Empty);
    }

    [Test]
    public async Task RaisingLoyalty_RaisesStandingAndSalesSoItSticks()
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.Traders.Single(trader => trader.Id == Traders.PRAPOR.ToString()).LoyaltyLevel = 2;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(Pmc.TradersInfo![Traders.PRAPOR].LoyaltyLevel, Is.EqualTo(2));
    }

    [Test]
    public async Task GrantingPrestige_FlagsSkippedLowerTiers()
    {
        var tiers = DI.GetInstance().GetService<TemplateTable>().Prestige.Elements;
        Pmc.Info!.SetPrestigeLevel(PrestigeGameModes.Pve, 2);
        Pmc.Prestige = new Dictionary<string, long> { { tiers[1].Id, 1 } };
        Pmc.Achievements = [];

        await _service.GrantPrestigeAsync(_profileId, 3, false);

        var tarcoins = tiers[2].Rewards.Where(reward => reward.Type == RewardType.Tarcoin).Sum(reward => reward.Value ?? 0);
        Assert.That(tarcoins, Is.GreaterThan(0));
        Assert.That(Pmc.TarCoinBalance, Is.EqualTo(tarcoins));
        Assert.That(Pmc.Info.GetPrestigeLevel(PrestigeGameModes.Pve), Is.EqualTo(3));

        Assert.That(Pmc.Prestige.Keys, Is.EquivalentTo(tiers.Take(3).Select(tier => tier.Id.ToString())));
        Assert.That(Pmc.Prestige[tiers[1].Id], Is.EqualTo(1));
    }

    [Test]
    public async Task EditingScavSkills_CreatesThemOnAScavWithoutSkills()
    {
        var profile = _saveServer.GetProfile(_profileId);
        Pmc.Skills = new Skills
        {
            Common = [new CommonSkill { Id = SkillTypes.Endurance, Progress = 300 }],
            Mastering = [],
            Points = 0,
        };
        profile.CharacterData!.ScavData = new PmcData();

        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.ScavSkills.Single(skill => skill.Id == nameof(SkillTypes.Endurance)).Level = 2;

        await _service.SaveEditsAsync(original, edited);

        Assert.That(profile.CharacterData.ScavData.Skills!.Common.Single().Progress, Is.EqualTo(200));
        Assert.That(Pmc.Skills.Common.Single().Progress, Is.EqualTo(300));
    }

    [Test]
    public void Validate_RejectsTooLongNickname()
    {
        var edited = _service.BuildEditModel(_profileId);
        edited.PmcNickname = new string('a', ProfileEditorService.MaxNicknameLength + 1);

        var errors = _service.Validate(edited);

        Assert.That(errors.Select(error => error.Key), Does.Contain("profiles-nickname-length"));
    }

    private PmcData Pmc
    {
        get { return _saveServer.GetProfile(_profileId).CharacterData!.PmcData!; }
    }

    private static QuestStatus CreateQuest(MongoId questId, QuestStatusEnum status)
    {
        return new QuestStatus
        {
            QId = questId,
            StartTime = 0,
            Status = status,
            StatusTimers = new Dictionary<QuestStatusEnum, double> { { status, 0 } },
            CompletedConditions = [],
        };
    }

    private async Task SetStatusAsync(MongoId questId, QuestStatusEnum status)
    {
        var original = _service.BuildEditModel(_profileId);
        var edited = original.Clone();
        edited.SendQuestRewards = false;
        edited.Quests.Single(quest => quest.Id == questId.ToString()).Status = status;

        await _service.SaveEditsAsync(original, edited);
    }

    private MongoId AddProfile()
    {
        var profileId = new MongoId();
        var experience = _profileHelper.GetExperience(40);
        var conditionId = new MongoId();

        var pmc = new PmcData
        {
            Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info
            {
                Nickname = "Tester",
                LowerNickname = "tester",
                Side = "Usec",
                Level = 40,
                Experience = experience,
            },
            Quests = [CreateQuest(_questId, QuestStatusEnum.AvailableForFinish)],
            TaskConditionCounters = new Dictionary<MongoId, TaskConditionCounter>
            {
                {
                    conditionId,
                    new TaskConditionCounter
                    {
                        Id = conditionId,
                        SourceId = _questId,
                        Type = "CounterCreator",
                        Value = 3,
                    }
                },
            },
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                {
                    Traders.PRAPOR,
                    new TraderInfo
                    {
                        LoyaltyLevel = 1,
                        Standing = 0,
                        SalesSum = 0,
                        Unlocked = true,
                    }
                },
            },
        };

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = profileId, Username = $"test-{profileId}" },
                CharacterData = new Characters { PmcData = pmc },
            }
        );

        return profileId;
    }
}
