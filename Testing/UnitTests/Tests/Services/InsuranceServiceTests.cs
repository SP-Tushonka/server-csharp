using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Commerce;

namespace UnitTests.Tests.Services;

[TestFixture]
public class InsuranceServiceTests
{
    private static readonly MongoId ArmorTpl = new("545cdb794bdc2d3a198b456a");

    private InsuranceService _insuranceService = null!;
    private ItemHelper _itemHelper = null!;
    private TraderHelper _traderHelper = null!;

    [OneTimeSetUp]
    public void Initialize()
    {
        var di = DI.GetInstance();
        _insuranceService = di.GetService<InsuranceService>();
        _itemHelper = di.GetService<ItemHelper>();
        _traderHelper = di.GetService<TraderHelper>();
    }

    [TestCase(0, 1, 0)]
    [TestCase(1050, 1, 0.01)]
    [TestCase(1050, 4, 0.02)]
    [TestCase(5100, 4, 0.1)]
    public void GetRoublePriceToInsureItemWithTrader_CharismaDiscount_GrowsWithLoyalty(double charisma, int loyaltyLevel, double discount)
    {
        var pmc = CreateProfile(charisma, loyaltyLevel);

        var price = _insuranceService.GetRoublePriceToInsureItemWithTrader(pmc, pmc.Inventory!.Items![0], Traders.THERAPIST);

        double? coefficient = _traderHelper.GetLoyaltyLevel(Traders.THERAPIST, pmc).InsurancePriceCoefficient;
        var fullPrice = Math.Ceiling(_itemHelper.GetStaticItemPrice(ArmorTpl) * coefficient!.Value / 100);

        Assert.That(price, Is.EqualTo(Math.Round(fullPrice * (1 - discount), MidpointRounding.AwayFromZero)));
    }

    private static PmcData CreateProfile(double charisma, int loyaltyLevel)
    {
        return new PmcData
        {
            Skills = new Skills { Common = [new CommonSkill { Id = SkillTypes.Charisma, Progress = charisma }] },
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                {
                    Traders.THERAPIST,
                    new TraderInfo { LoyaltyLevel = loyaltyLevel }
                },
            },
            Inventory = new BotBaseInventory { Items = [new Item { Id = new MongoId(), Template = ArmorTpl }] },
        };
    }
}
