using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTarkov.Server.Web.Models.Profiles;
using SPTarkov.Server.Web.Services;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class ItemGiveServiceTests
{
    private SaveServer _saveServer = null!;
    private ItemGiveService _service = null!;
    private MongoId _profileId;

    [SetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _saveServer = di.GetService<SaveServer>();
        _service = new ItemGiveService(
            di.GetService<TemplateTable>(),
            di.GetService<ItemHelper>(),
            di.GetService<InventoryHelper>(),
            di.GetService<PresetHelper>(),
            di.GetService<ItemFilterService>(),
            di.GetService<LocaleService>(),
            di.GetService<MailSendService>(),
            di.GetService<TarcoinStoreService>(),
            _saveServer,
            di.GetService<ICloner>()
        );

        _profileId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new Info { ProfileId = _profileId, Username = $"test-{_profileId}" },
                CharacterData = new Characters { PmcData = new PmcData() },
                DialogueRecords = [],
            }
        );
    }

    [TearDown]
    public void TearDown()
    {
        _saveServer.RemoveProfile(_profileId);
    }

    [Test]
    public void Search_FindsItemsByIdAndLeavesOutNonGiveableOnes()
    {
        Assert.That(_service.Search(ItemTpl.MONEY_ROUBLES.ToString()).Single().Tpl, Is.EqualTo(ItemTpl.MONEY_ROUBLES.ToString()));
        Assert.That(
            _service.Search("stash").All(option => !option.Category.Contains("Stash", StringComparison.OrdinalIgnoreCase)),
            Is.True
        );
    }

    [TestCase("64897ffc3656831810043165", true)]
    [TestCase("665829424de4820934746ce6", true)]
    [TestCase("634959225289190e5e773b3b", true)]
    [TestCase("66a3896972c8e72507028806", false)]
    public void GetOption_RandomLootContainer_NeedsLootToBeGiveable(string tpl, bool giveable)
    {
        Assert.That(_service.GetOption(tpl) is not null, Is.EqualTo(giveable));
    }

    [Test]
    public void Search_BrowsesATopLevelCategoryWithoutAQuery()
    {
        var roubles = _service.GetOption(ItemTpl.MONEY_ROUBLES.ToString())!;

        Assert.That(_service.Categories.Select(category => category.Id), Does.Contain(roubles.RootCategoryId));
        Assert.That(_service.Search(null, roubles.RootCategoryId, 100).Select(option => option.Tpl), Does.Contain(roubles.Tpl));
        Assert.That(_service.Search(null), Is.Empty);
        Assert.That(roubles.Price, Is.EqualTo(1));
    }

    [Test]
    public void CountMailItems_SplitsStacksAtTheGameStackSize()
    {
        var roubles = _service.GetOption(ItemTpl.MONEY_ROUBLES.ToString())!;

        Assert.That(_service.CountMailItems(new GiveItemLine(roubles.Tpl, roubles.StackMaxSize * 2 + 1)), Is.EqualTo(3));
    }

    [Test]
    public async Task Give_MailsSplitStacksAndAssembledPresets()
    {
        var roubles = _service.GetOption(ItemTpl.MONEY_ROUBLES.ToString())!;
        var preset = _service.GetOption(ItemTpl.ASSAULTRIFLE_KALASHNIKOV_AK74N_545X39_ASSAULT_RIFLE.ToString())!;
        Assert.That(preset.IsPreset, Is.True);

        var sent = await _service.GiveAsync(
            _profileId,
            [new GiveItemLine(roubles.Tpl, roubles.StackMaxSize + 1), new GiveItemLine(preset.Tpl, 1)],
            "Test delivery",
            foundInRaid: true
        );

        var attachments = _saveServer
            .GetProfile(_profileId)
            .DialogueRecords!.Values.SelectMany(dialogue => dialogue.Messages ?? [])
            .SelectMany(message => message.Items?.Data ?? [])
            .ToList();

        Assert.That(sent, Is.EqualTo(3));
        Assert.That(attachments.Count(item => item.Template == ItemTpl.MONEY_ROUBLES), Is.EqualTo(2));
        Assert.That(attachments.Count, Is.GreaterThan(3), "the preset arrives with its attachments");
    }

    [Test]
    public async Task Give_AddsTarcoinsToTheBalanceInsteadOfTheMail()
    {
        var profile = _saveServer.GetProfile(_profileId);
        var tarcoins = new GiveItemLine(ItemTpl.MONEY_TARCOIN.ToString(), 1_500);

        Assert.That(_service.GetOption(tarcoins.Tpl), Is.Not.Null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GiveAsync(_profileId, [tarcoins], "Coins", foundInRaid: false));

        profile.CharacterData!.PmcData!.Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info();
        profile.CharacterData.PmcData.TarCoinBalance = 100;
        var sent = await _service.GiveAsync(_profileId, [tarcoins], "Coins", foundInRaid: false);

        Assert.That(sent, Is.Zero);
        Assert.That(profile.CharacterData.PmcData.TarCoinBalance, Is.EqualTo(1_600));
        Assert.That(profile.DialogueRecords, Is.Empty);
    }

    [Test]
    public async Task Give_RejectsDeliveriesOverTheLimit()
    {
        var roubles = _service.GetOption(ItemTpl.MONEY_ROUBLES.ToString())!;
        var line = new GiveItemLine(roubles.Tpl, roubles.StackMaxSize * (ItemGiveService.MaxItemsPerDelivery + 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GiveAsync(_profileId, [line], "Too much", foundInRaid: false));
    }
}
