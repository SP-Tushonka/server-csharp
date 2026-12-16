using NUnit.Framework;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Health;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils.Cloners;

namespace UnitTests.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class HealthControllerTests
{
    private HealthController _healthController = null!;
    private SaveServer _saveServer = null!;
    private MongoId _sessionId;
    private PmcData _pmc = null!;

    [SetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _healthController = di.GetService<HealthController>();
        _saveServer = di.GetService<SaveServer>();

        var profileHelper = di.GetService<ProfileHelper>();
        var template = di.GetService<ICloner>().Clone(profileHelper.GetProfileTemplateForSide("Standard", "Usec"))!;
        _sessionId = new MongoId();
        _pmc = template.Character!;
        _pmc.Id = _sessionId;
        _pmc.SessionId = _sessionId;
        _pmc.Info!.Experience = 0;
        _pmc.Inventory!.Items = [new Item { Id = _pmc.Inventory.Stash!.Value, Template = ItemTpl.STASH_STANDARD_STASH_10X30 }];

        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = _sessionId, Edition = "Standard" },
                CharacterData = new Characters { PmcData = _pmc, ScavData = new PmcData() },
                DialogueRecords = [],
                SptData = profileHelper.GetDefaultSptDataObject(),
                InsuranceList = [],
                TraderPurchases = [],
            }
        );
        di.GetService<TraderHelper>().ResetTrader(_sessionId, Traders.THERAPIST);
    }

    [TearDown]
    public void TearDown()
    {
        _saveServer.RemoveProfile(_sessionId);
    }

    [Test]
    public void OffRaidEat_PartOfAnItem_AppliesThatShareAdjustedBySkills()
    {
        SetSkill(SkillTypes.Metabolism, 2350);
        SetSkill(SkillTypes.Immunity, 1000);
        SetVitals(energy: 20, hydration: 80);

        // 100 uses, 100 energy and -99 hydration
        Eat(ItemTpl.FOOD_JAR_OF_DEVILDOG_MAYO, 25);

        Assert.That(_pmc.Health!.Energy!.Current, Is.EqualTo(20 + 25 * 1.23).Within(0.001));
        Assert.That(_pmc.Health.Hydration!.Current, Is.EqualTo(80 - 24.75 * 0.9).Within(0.001));
        Assert.That(_pmc.Info!.Experience, Is.EqualTo(30));
        Assert.That(_pmc.GetSkillFromProfile(SkillTypes.Metabolism)!.Progress, Is.GreaterThan(2350));
    }

    [Test]
    public void OffRaidEat_AlmostFull_OnlyRewardsWhatWasMissing()
    {
        SetVitals(energy: 100, hydration: 94.5);

        Eat(ItemTpl.DRINK_CAN_OF_ICE_GREEN_TEA, 1);

        Assert.That(_pmc.Health!.Hydration!.Current, Is.EqualTo(100));
        Assert.That(_pmc.Info!.Experience, Is.EqualTo(5));
    }

    [Test]
    public void OffRaidHeal_GivesExperienceForHealthRestored()
    {
        var chest = _pmc.Health!.BodyParts!["Chest"].Health!;
        chest.Current = chest.Maximum - 7.5;

        _healthController.OffRaidHeal(
            _pmc,
            new OffraidHealRequestData
            {
                Item = AddItem(ItemTpl.MEDKIT_SALEWA_FIRST_AID_KIT),
                Part = "Chest",
                Count = 10,
            },
            _sessionId
        );

        Assert.That(chest.Current, Is.EqualTo(chest.Maximum));
        Assert.That(_pmc.Info!.Experience, Is.EqualTo(7));
    }

    [Test]
    public void HealthTreatment_TrainsCharisma()
    {
        var money = AddItem(ItemTpl.MONEY_ROUBLES, 100_000);

        _healthController.HealthTreatment(
            _pmc,
            new HealthTreatmentRequestData
            {
                Action = "RestoreHealth",
                Items = [new() { Id = money, Count = 30_000 }],
                Difference = new Difference { BodyParts = [] },
            },
            _sessionId
        );

        Assert.That(_pmc.GetSkillFromProfile(SkillTypes.Charisma)!.Progress, Is.GreaterThan(0));
    }

    private void Eat(MongoId tpl, int count)
    {
        _healthController.OffRaidEat(_pmc, new OffraidEatRequestData { Item = AddItem(tpl), Count = count }, _sessionId);
    }

    private MongoId AddItem(MongoId tpl, double stackSize = 1)
    {
        var item = new Item
        {
            Id = new MongoId(),
            Template = tpl,
            ParentId = _pmc.Inventory!.Stash.ToString(),
            SlotId = "hideout",
            Upd = new Upd { StackObjectsCount = stackSize },
        };
        _pmc.Inventory.Items!.Add(item);

        return item.Id;
    }

    private void SetSkill(SkillTypes skill, double progress)
    {
        _pmc.GetSkillFromProfile(skill)!.Progress = progress;
    }

    private void SetVitals(double energy, double hydration)
    {
        _pmc.Health!.Energy = new CurrentMinMax { Current = energy, Maximum = 100 };
        _pmc.Health.Hydration = new CurrentMinMax { Current = hydration, Maximum = 100 };
    }
}
