using System.Text.Json.Nodes;
using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Migration;
using SPTarkov.Server.Core.Migration.Migrations.Fixes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers.SaveLoad;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using CharacterInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using Customization = SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization;
using Insurance = SPTarkov.Server.Core.Models.Eft.Profile.Insurance;
using ProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace UnitTests.Tests.Services;

[TestFixture]
public class DisabledModdedContentServiceTests
{
    private static readonly MongoId RealStash = new("566abbc34bdc2d92178b4576");
    private static readonly MongoId RealInventory = new("55d7217a4bdc2d86028b456d");
    private static readonly MongoId RealGun = ItemTpl.PISTOL_GLOCK_17_9X19;
    private static readonly MongoId RealPart = ItemTpl.MARKSMANRIFLE_VSS_VINTOREZ_9X39_SPECIAL_SNIPER_RIFLE;

    private static readonly MongoId UnheardStash = new("6602bcf19cc643f44a04274b");
    private static readonly MongoId ItemsCase = new("5c0a840b86f7742ffa4f2482");
    private static readonly MongoId RaidBackpack = new("5df8a4d786f77412672a1e3b");
    private static readonly MongoId M4 = new("5447a9cd4bdc2dbd208b4567");
    private static readonly MongoId M995 = new("59e690b686f7746c9f75e848");
    private static readonly MongoId MlokHandguard = new("6034e3e20ddce744014cb878");
    private static readonly MongoId CantileverMount = new("6269220d70b6c02e665f2635");
    private static readonly MongoId Peq15 = new("544909bb4bdc2d6f028b4577");
    private static readonly MongoId Slick = new("5e4abb5086f77406975c9342");
    private static readonly MongoId KibaArmsPlate = new("656fa76500d62bcd2e024080");
    private static readonly MongoId SlickSoftArmourFront = new("6575e71760703324250610c3");
    private static readonly MongoId SlickSoftArmourBack = new("6575e72660703324250610c7");

    private readonly List<MongoId> _addedItems = [];
    private readonly Dictionary<MongoId, TemplateItem> _replacedItems = [];
    private readonly List<MongoId> _addedTraders = [];
    private readonly List<MongoId> _addedQuests = [];
    private readonly List<MongoId> _addedCustomisation = [];
    private readonly List<MongoId> _addedProfiles = [];

    private DisabledModdedContentService _service = default!;
    private TemplateTable _templates = default!;
    private TradersTable _traders = default!;
    private SaveServer _saveServer = default!;
    private JsonUtil _jsonUtil = default!;
    private ICloner _cloner = default!;
    private CoreConfig _coreConfig = default!;
    private GlobalTable _globals = default!;
    private Mastering[] _originalMastering = default!;
    private InventoryHelper _inventoryHelper = default!;
    private MongoId _realBackpack;

    private MongoId _stashId;
    private MongoId _sortingTableId;
    private MongoId _equipmentId;

    [OneTimeSetUp]
    public void Initialize()
    {
        var di = DI.GetInstance();
        _service = di.GetService<DisabledModdedContentService>();
        _templates = di.GetService<TemplateTable>();
        _traders = di.GetService<TradersTable>();
        _saveServer = di.GetService<SaveServer>();
        _jsonUtil = di.GetService<JsonUtil>();
        _cloner = di.GetService<ICloner>();
        _coreConfig = di.GetService<CoreConfig>();
        _globals = di.GetService<GlobalTable>();
        _originalMastering = _globals.Configuration.Mastering;
        _inventoryHelper = di.GetService<InventoryHelper>();
        _realBackpack = _templates.Items.Values.First(item => item.Properties?.Grids?.Count() >= 2).Id;
    }

    [TearDown]
    public void RemoveTestContent()
    {
        _coreConfig.Fixes.PurgeDisabledModdedContent = false;
        _globals.Configuration.Mastering = _originalMastering;
        _addedItems.ForEach(id => _templates.Items.Remove(id));
        foreach (var replaced in _replacedItems)
        {
            _templates.Items[replaced.Key] = replaced.Value;
        }

        _replacedItems.Clear();
        _addedTraders.ForEach(id => _traders.Remove(id));
        _addedQuests.ForEach(id => _templates.Quests.Remove(id));
        _addedCustomisation.ForEach(id => _templates.Customization.Remove(id));
        _addedProfiles.ForEach(id => _saveServer.RemoveProfile(id));
        _addedItems.Clear();
        _addedTraders.Clear();
        _addedQuests.Clear();
        _addedCustomisation.Clear();
        _addedProfiles.Clear();
    }

    [Test]
    public void ProfileWithNothingMissing_IsLeftAlone()
    {
        var profile = CreateProfile();
        var gun = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 0));
        var itemCount = Items(profile).Count;

        Process(profile);

        Assert.That(Items(profile), Has.Count.EqualTo(itemCount));
        Assert.That(Items(profile), Does.Contain(gun));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void VanillaGunWithModdedPart_IsStoredWhole_AndComesBackIntact()
    {
        var profile = CreateProfile();
        var modPart = new MongoId();
        var gun = AddItem(profile, RealGun, _stashId, "hideout", Grid(3, 2));
        var barrel = AddItem(profile, modPart, gun.Id, "mod_barrel");
        var muzzle = AddItem(profile, RealPart, barrel.Id, "mod_muzzle");
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = Traders.PRAPOR, ItemId = gun.Id });
        Pmc(profile).Inventory!.FastPanel!["Item4"] = gun.Id;

        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(gun.Id).And.Not.Contain(barrel.Id).And.Not.Contain(muzzle.Id));
        Assert.That(Pmc(profile).InsuredItems, Is.Empty);
        Assert.That(Pmc(profile).Inventory!.FastPanel, Is.Empty);

        EnableItem(modPart, RealPart);
        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        var restoredGun = Items(reloaded).Single(item => item.Id == gun.Id);
        Assert.That(restoredGun.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(restoredGun.GetParsedLocation()!.X, Is.EqualTo(3));
        Assert.That(restoredGun.GetParsedLocation()!.Y, Is.EqualTo(2));
        Assert.That(Items(reloaded).Single(item => item.Id == barrel.Id).ParentId, Is.EqualTo(gun.Id.ToString()));
        Assert.That(Items(reloaded).Single(item => item.Id == muzzle.Id).ParentId, Is.EqualTo(barrel.Id.ToString()));
        Assert.That(Pmc(reloaded).InsuredItems!.Single().ItemId, Is.EqualTo(gun.Id));
        Assert.That(Pmc(reloaded).Inventory!.FastPanel!["Item4"], Is.EqualTo(gun.Id));
        Assert.That(reloaded.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void ModdedBackpack_GivesLootToFreeStashSpace_AndReturnsEmpty()
    {
        var profile = CreateProfile();
        var modBackpack = new MongoId();
        var backpack = AddItem(profile, modBackpack, _stashId, "hideout", Grid(0, 0));
        var firstGrid = _templates.Items[_realBackpack].Properties!.Grids!.First().Name;
        var lootGun = AddItem(profile, RealGun, backpack.Id, firstGrid, Grid(0, 0));
        var lootPart = AddItem(profile, RealPart, lootGun.Id, "mod_muzzle");

        Process(profile);

        var rescued = Items(profile).Single(item => item.Id == lootGun.Id);
        Assert.That(rescued.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(rescued.SlotId, Is.EqualTo("hideout"));
        Assert.That(Items(profile).Single(item => item.Id == lootPart.Id).ParentId, Is.EqualTo(lootGun.Id.ToString()));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(backpack.Id));

        EnableItem(modBackpack, _realBackpack);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == backpack.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == lootGun.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void ModdedItemInsideModdedCase_ReturnsToTheCase()
    {
        var profile = CreateProfile();
        var modCase = new MongoId();
        var modItem = new MongoId();
        var caseItem = AddItem(profile, modCase, _stashId, "hideout", Grid(0, 0));
        var firstGrid = _templates.Items[_realBackpack].Properties!.Grids!.First().Name;
        var inner = AddItem(profile, modItem, caseItem.Id, firstGrid, Grid(0, 0));

        Process(profile);
        EnableItem(modCase, _realBackpack);
        EnableItem(modItem, ItemTpl.MONEY_ROUBLES);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == inner.Id).ParentId, Is.EqualTo(caseItem.Id.ToString()));
    }

    [Test]
    public void OriginalSpotTaken_GoesToFreeStashSpace()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var stored = AddItem(profile, modItem, _stashId, "hideout", Grid(5, 5));

        Process(profile);
        AddItem(profile, RealPart, _stashId, "hideout", Grid(5, 5));
        EnableItem(modItem, RealGun);
        Process(profile);

        var placed = Items(profile).Single(item => item.Id == stored.Id);
        Assert.That(placed.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(placed.GetParsedLocation()!.Y, Is.Not.EqualTo(5));
    }

    [Test]
    public void ModdedAmmoLoadedInVanillaMagazine_StoresTheMagazine()
    {
        var profile = CreateProfile();
        var modRound = new MongoId();
        var magazine = AddItem(profile, RealPart, _stashId, "hideout", Grid(0, 0));
        var round = AddItem(profile, modRound, magazine.Id, "cartridges", 0);

        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(Items(reloaded).Select(item => item.Id), Does.Not.Contain(magazine.Id).And.Not.Contain(round.Id));

        EnableItem(modRound, RealGun);
        Process(reloaded);

        Assert.That(Items(reloaded).Single(item => item.Id == round.Id).ParentId, Is.EqualTo(magazine.Id.ToString()));
    }

    [Test]
    public void FullStash_SendsLootToTheSortingTable_AndWithBothFullItStaysStored()
    {
        var profile = CreateProfile();
        var modBackpack = new MongoId();
        var backpack = AddItem(profile, modBackpack, _equipmentId, "Backpack");
        var firstGrid = _templates.Items[_realBackpack].Properties!.Grids!.First().Name;
        var loot = AddItem(profile, RealGun, backpack.Id, firstGrid, Grid(0, 0));
        var stashSize = _inventoryHelper.GetStashSize(Pmc(profile));
        for (var column = 0; column < stashSize.Width; column++)
        {
            for (var row = 0; row < stashSize.Height; row++)
            {
                AddItem(profile, ItemTpl.MONEY_ROUBLES, _stashId, "hideout", Grid(column, row));
            }
        }

        var tableFillers = new List<Item>();
        for (var column = 0; column < 10; column++)
        {
            for (var row = 0; row < 45; row++)
            {
                tableFillers.Add(AddItem(profile, ItemTpl.MONEY_ROUBLES, _sortingTableId, "hideout", Grid(column, row)));
            }
        }

        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(loot.Id));
        Assert.That(profile.DisabledModdedContent, Is.Not.Null);

        var fillerIds = tableFillers.Select(item => item.Id).ToHashSet();
        Items(profile).RemoveAll(item => fillerIds.Contains(item.Id));
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == loot.Id).ParentId, Is.EqualTo(_sortingTableId.ToString()));
    }

    [Test]
    public void MissingTrader_StoresStandingMailAndInsurance_WithTimersPaused_AndDropsPurchases()
    {
        var profile = CreateProfile();
        var traderId = new MongoId();
        var storedAt = TimeNow();
        Pmc(profile).TradersInfo![traderId] = new TraderInfo { LoyaltyLevel = 3 };
        profile.CharacterData!.ScavData!.TradersInfo![traderId] = new TraderInfo { LoyaltyLevel = 1 };
        profile.TraderPurchases![traderId] = [];
        profile.DialogueRecords![traderId] = new Dialogue
        {
            Id = traderId,
            Type = MessageType.NpcTraderMessage,
            Messages =
            [
                new Message
                {
                    Id = new MongoId(),
                    UserId = traderId,
                    DateTime = storedAt - 100,
                    UtcDateTime = storedAt - 100,
                },
            ],
        };
        profile.InsuranceList!.Add(
            new Insurance
            {
                TraderId = traderId,
                ScheduledTime = (int)storedAt + 500,
                Items = [],
            }
        );

        Process(profile);

        Assert.That(Pmc(profile).TradersInfo, Does.Not.ContainKey(traderId));
        Assert.That(profile.TraderPurchases, Does.Not.ContainKey(traderId));
        Assert.That(profile.DialogueRecords, Does.Not.ContainKey(traderId));
        Assert.That(profile.InsuranceList, Is.Empty);

        var section = profile.DisabledModdedContent!["insurance"]!["packages"]![0]!.AsObject();
        section["storedAt"] = storedAt - 1000;
        var dialogues = profile.DisabledModdedContent!["dialogues"]![0]!.AsObject();
        dialogues["storedAt"] = storedAt - 1000;

        _traders[traderId] = _traders[Traders.PRAPOR];
        _addedTraders.Add(traderId);
        Process(profile);

        Assert.That(Pmc(profile).TradersInfo![traderId].LoyaltyLevel, Is.EqualTo(3));
        Assert.That(profile.CharacterData!.ScavData!.TradersInfo, Does.ContainKey(traderId));
        Assert.That(profile.TraderPurchases, Does.Not.ContainKey(traderId));
        Assert.That(profile.InsuranceList!.Single().ScheduledTime, Is.GreaterThanOrEqualTo(storedAt + 1500));
        Assert.That(profile.DialogueRecords![traderId].Messages!.Single().DateTime, Is.GreaterThanOrEqualTo(storedAt + 900));
    }

    [Test]
    public void DialogueFromSomethingThatIsNotATrader_IsKept()
    {
        var profile = CreateProfile();
        var botId = new MongoId();
        profile.DialogueRecords![botId] = new Dialogue
        {
            Id = botId,
            Type = MessageType.UserMessage,
            Messages = [new Message { Id = new MongoId(), UserId = botId }],
        };

        Process(profile);

        Assert.That(profile.DialogueRecords, Does.ContainKey(botId));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [TestCase(604800)]
    [TestCase(0)]
    public void ModdedAttachmentInMailFromInstalledTrader_IsPulledOut(int maxStorageTime)
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var stashId = new MongoId();
        var attachment = new Item
        {
            Id = new MongoId(),
            Template = modItem,
            ParentId = stashId.ToString(),
            SlotId = "main",
        };
        var message = new Message
        {
            Id = new MongoId(),
            UserId = Traders.PRAPOR,
            DateTime = TimeNow() - 3600,
            MaxStorageTime = maxStorageTime,
            HasRewards = true,
            Items = new MessageItems { Stash = stashId, Data = [attachment] },
        };
        profile.DialogueRecords![Traders.PRAPOR] = new Dialogue
        {
            Id = Traders.PRAPOR,
            Type = MessageType.NpcTraderMessage,
            Messages = [message],
        };

        Process(profile);

        Assert.That(message.Items!.Data, Is.Empty);
        Assert.That(message.HasRewards, Is.False);
        Assert.That(message.RewardCollected, Is.True);

        EnableItem(modItem, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == attachment.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void CollectedAndExpiredMail_DropModdedAttachments_InsteadOfHandingThemOutAgain()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var stashId = new MongoId();
        var collected = new Message
        {
            Id = new MongoId(),
            UserId = Traders.PRAPOR,
            DateTime = TimeNow(),
            MaxStorageTime = 604800,
            RewardCollected = true,
            Items = new MessageItems
            {
                Stash = stashId,
                Data = [new Item { Id = new MongoId(), Template = modItem, ParentId = stashId.ToString(), SlotId = "main" }],
            },
        };
        var expired = new Message
        {
            Id = new MongoId(),
            UserId = Traders.PRAPOR,
            DateTime = TimeNow() - 700000,
            MaxStorageTime = 604800,
            HasRewards = true,
            Items = new MessageItems
            {
                Stash = stashId,
                Data = [new Item { Id = new MongoId(), Template = modItem, ParentId = stashId.ToString(), SlotId = "main" }],
            },
        };
        profile.DialogueRecords![Traders.PRAPOR] = new Dialogue
        {
            Id = Traders.PRAPOR,
            Type = MessageType.NpcTraderMessage,
            Messages = [collected, expired],
        };

        Process(profile);

        Assert.That(collected.Items!.Data, Is.Empty);
        Assert.That(expired.Items!.Data, Is.Empty);
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingQuest_KeepsProgress_UntilItReturns()
    {
        var profile = CreateProfile();
        var questId = new MongoId();
        var counterId = new MongoId();
        Pmc(profile)
            .Quests!.Add(
                new QuestStatus
                {
                    QId = questId,
                    StartTime = 123,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        Pmc(profile).TaskConditionCounters![counterId] = new TaskConditionCounter
        {
            Id = counterId,
            SourceId = questId,
            Value = 4,
        };

        Process(profile);

        Assert.That(Pmc(profile).Quests, Is.Empty);
        Assert.That(Pmc(profile).TaskConditionCounters, Is.Empty);

        _templates.Quests[questId] = _templates.Quests.Values.First();
        _addedQuests.Add(questId);
        Process(profile);

        Assert.That(Pmc(profile).Quests!.Single().QId, Is.EqualTo(questId));
        Assert.That(Pmc(profile).TaskConditionCounters![counterId].Value, Is.EqualTo(4));
    }

    [Test]
    public void CraftWithMissingRecipe_IsCleared_AndToolsGoBackToTheStash()
    {
        var profile = CreateProfile();
        var modRecipe = new MongoId();
        var scavCase = new MongoId();
        var tool = new Item { Id = new MongoId(), Template = RealPart };
        Pmc(profile).Hideout!.Production![modRecipe] = new Production { RecipeId = modRecipe, SptRequiredTools = [tool] };
        Pmc(profile).Hideout!.Production![scavCase] = new Production { RecipeId = scavCase, SptIsScavCase = true };

        Process(profile);

        Assert.That(Pmc(profile).Hideout!.Production, Does.Not.ContainKey(modRecipe));
        Assert.That(Pmc(profile).Hideout!.Production, Does.ContainKey(scavCase));
        Assert.That(Items(profile).Single(item => item.Id == tool.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void CraftWithRecipe_KeepsRunning_WithoutItsMissingToolsAndSacrifices()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var recipeId = DI.GetInstance().GetService<HideoutTable>().Production.Recipes![0].Id;
        var cultistCraftId = new MongoId();
        var tool = new Item { Id = new MongoId(), Template = modItem };
        var craft = new Production { RecipeId = recipeId, SptRequiredTools = [tool] };
        var cultistCraft = new Production
        {
            RecipeId = cultistCraftId,
            SptIsCultistCircle = true,
            GivenItemsInStart = [new Item { Id = new MongoId(), Template = modItem }],
        };
        Pmc(profile).Hideout!.Production![recipeId] = craft;
        Pmc(profile).Hideout!.Production![cultistCraftId] = cultistCraft;

        Process(profile);

        Assert.That(Pmc(profile).Hideout!.Production, Does.ContainKey(recipeId).And.ContainKey(cultistCraftId));
        Assert.That(craft.SptRequiredTools, Is.Empty);
        Assert.That(cultistCraft.GivenItemsInStart, Is.Empty);

        EnableItem(modItem, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == tool.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void MissingCustomisation_SwapsToDefault_AndRestores()
    {
        var profile = CreateProfile();
        var modBody = new MongoId();
        var modUnlock = new MongoId();
        var modWall = new MongoId();
        Pmc(profile).Customization!.Body = modBody;
        Pmc(profile).Hideout!.Customization = new Dictionary<string, MongoId> { ["Wall"] = modWall };
        profile.CustomisationUnlocks!.Add(
            new CustomisationStorage
            {
                Id = modUnlock,
                Source = "achievement",
                Type = "suite",
            }
        );

        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.Not.EqualTo(modBody));
        Assert.That(_templates.Customization, Does.ContainKey(Pmc(profile).Customization!.Body!.Value));
        Assert.That(_templates.Customization, Does.ContainKey(Pmc(profile).Hideout!.Customization!["Wall"]));
        Assert.That(profile.CustomisationUnlocks, Is.Empty);

        var existing = _templates.Customization.Values.First();
        foreach (var id in new[] { modBody, modUnlock, modWall })
        {
            _templates.Customization[id] = existing;
            _addedCustomisation.Add(id);
        }

        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(modBody));
        Assert.That(Pmc(profile).Hideout!.Customization!["Wall"], Is.EqualTo(modWall));
        Assert.That(profile.CustomisationUnlocks!.Single().Id, Is.EqualTo(modUnlock));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void StoredCustomisation_DoesNotReplaceWhatThePlayerPickedSince()
    {
        var profile = CreateProfile();
        var modBody = new MongoId();
        var modWall = new MongoId();
        Pmc(profile).Customization!.Body = modBody;
        Pmc(profile).Hideout!.Customization = new Dictionary<string, MongoId> { ["Wall"] = modWall };

        Process(profile);

        var newerChoice = _templates.Customization.Keys.First(id => id != Pmc(profile).Customization!.Body);
        Pmc(profile).Customization!.Body = newerChoice;
        Pmc(profile).Hideout!.Customization!["Wall"] = newerChoice;
        EnableCustomisation(modBody);
        EnableCustomisation(modWall);
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(newerChoice));
        Assert.That(Pmc(profile).Hideout!.Customization!["Wall"], Is.EqualTo(newerChoice));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void SecondDisabledOutfit_ReplacesTheFirst_AndOnlyItReturns()
    {
        var profile = CreateProfile();
        var firstBody = new MongoId();
        var secondBody = new MongoId();
        Pmc(profile).Customization!.Body = firstBody;

        Process(profile);

        var defaultBody = Pmc(profile).Customization!.Body;
        Pmc(profile).Customization!.Body = secondBody;
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(defaultBody));

        EnableCustomisation(firstBody);
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(defaultBody));

        EnableCustomisation(secondBody);
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(secondBody));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingHeadAndVoice_SwapToDefault_AndRestore()
    {
        var profile = CreateProfile();
        var modHead = new MongoId();
        var modVoice = new MongoId();
        Pmc(profile).Customization!.Head = modHead;
        Pmc(profile).Customization!.Voice = modVoice;

        Process(profile);

        Assert.That(_templates.Customization[Pmc(profile).Customization!.Head!.Value].Name, Is.EqualTo("DefaultUsecHead"));
        Assert.That(_templates.Customization, Does.ContainKey(Pmc(profile).Customization!.Voice!.Value));

        EnableCustomisation(modHead);
        EnableCustomisation(modVoice);
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Head, Is.EqualTo(modHead));
        Assert.That(Pmc(profile).Customization!.Voice, Is.EqualTo(modVoice));
    }

    [Test]
    public void HeadAndVoiceMigrations_LeaveDisabledModContentToTheHandler()
    {
        var migrations = DI.GetInstance().GetService<IEnumerable<IProfileMigration>>().ToList();
        var headFix = migrations.OfType<InvalidPmcHeadFix>().Single();
        var voiceFix = migrations.OfType<InvalidPmcVoiceFix>().Single();
        var realHead = _templates.Customization.Values.First(item => item.Name == "DefaultUsecHead").Id;
        var realVoice = _templates.Customization[DI.GetInstance().GetService<DefaultCustomisationHelper>().GetDefaultVoice("Usec")!.Id].Id;
        var empty = MongoId.Empty();

        Assert.That(headFix.CanMigrate(CustomisationJson("Head", new MongoId()), []), Is.False);
        Assert.That(headFix.CanMigrate(CustomisationJson("Head", realHead), []), Is.False);
        Assert.That(headFix.CanMigrate(CustomisationJson("Head", realVoice), []), Is.True);
        Assert.That(headFix.CanMigrate(CustomisationJson("Head", empty), []), Is.True);

        Assert.That(voiceFix.CanMigrate(CustomisationJson("Voice", new MongoId()), []), Is.False);
        Assert.That(voiceFix.CanMigrate(CustomisationJson("Voice", realVoice), []), Is.False);
        Assert.That(voiceFix.CanMigrate(CustomisationJson("Voice", realHead), []), Is.True);
        Assert.That(voiceFix.CanMigrate(CustomisationJson("Voice", empty), []), Is.True);
    }

    [Test]
    public void PocketMigration_LeavesModdedPmcPocketsToTheHandler_AndStillAddsMissingOnes()
    {
        var pocketFix = DI.GetInstance().GetService<IEnumerable<IProfileMigration>>().OfType<InvalidPocketFix>().Single();
        JsonObject Profile(JsonArray items)
        {
            return new JsonObject
            {
                ["characters"] = new JsonObject { ["pmc"] = new JsonObject { ["Inventory"] = new JsonObject { ["items"] = items } } },
            };
        }

        var moddedPockets = Profile([new JsonObject { ["slotId"] = "Pockets", ["_tpl"] = new MongoId().ToString() }]);

        Assert.That(pocketFix.CanMigrate(moddedPockets, []), Is.False);
        Assert.That(pocketFix.CanMigrate(Profile([]), []), Is.True);
    }

    [Test]
    public void ModdedPockets_SwapToDefault_LootComesOut_AndTheyReturn()
    {
        var profile = CreateProfile();
        var modPockets = new MongoId();
        var modSpecialItem = new MongoId();
        var pockets = AddItem(profile, modPockets, _equipmentId, "Pockets");
        var loot = AddItem(profile, RealPart, pockets.Id, "pocket1", Grid(0, 0));
        var specialItem = AddItem(profile, RealGun, pockets.Id, "SpecialSlot1");
        var moddedSpecialItem = AddItem(profile, modSpecialItem, pockets.Id, "SpecialSlot2");

        Process(profile);

        var replacement = Items(profile).Single(item => item.SlotId == "Pockets");
        Assert.That(replacement.Template, Is.EqualTo(new MongoId(InvalidPocketFix.DEFAULT_POCKETS)));
        Assert.That(replacement.ParentId, Is.EqualTo(_equipmentId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == loot.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == specialItem.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(moddedSpecialItem.Id));

        var putInDefaultPockets = AddItem(profile, ItemTpl.MONEY_ROUBLES, replacement.Id, "pocket1", Grid(0, 0));
        EnableItem(modPockets, new MongoId(InvalidPocketFix.DEFAULT_POCKETS));
        EnableItem(modSpecialItem, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.SlotId == "Pockets").Id, Is.EqualTo(pockets.Id));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(replacement.Id));
        Assert.That(Items(profile).Single(item => item.Id == putInDefaultPockets.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == moddedSpecialItem.Id).ParentId, Is.EqualTo(pockets.Id.ToString()));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void ModdedItemInSpecialSlot_LeavesVanillaPocketsAlone()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var pockets = AddItem(profile, new MongoId(InvalidPocketFix.DEFAULT_POCKETS), _equipmentId, "Pockets");
        var special = AddItem(profile, modItem, pockets.Id, "SpecialSlot1");

        Process(profile);

        Assert.That(Items(profile).Single(item => item.SlotId == "Pockets").Id, Is.EqualTo(pockets.Id));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(special.Id));

        EnableItem(modItem, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == special.Id).ParentId, Is.EqualTo(pockets.Id.ToString()));
    }

    [Test]
    public void MannequinPockets_AreSwappedWithoutStoringTheMannequin()
    {
        var profile = CreateProfile();
        var modPockets = new MongoId();
        var mannequin = AddItem(profile, RealInventory, _stashId, "Mannequin_1");
        var pockets = AddItem(profile, modPockets, mannequin.Id, "Pockets");

        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Contain(mannequin.Id).And.Not.Contain(pockets.Id));
        Assert.That(Items(profile).Single(item => item.SlotId == "Pockets").ParentId, Is.EqualTo(mannequin.Id.ToString()));
    }

    [Test]
    public void StoredPockets_AreDropped_WhenTheirReplacementIsGone()
    {
        var profile = CreateProfile();
        var modPockets = new MongoId();
        AddItem(profile, modPockets, _equipmentId, "Pockets");

        Process(profile);
        Items(profile).RemoveAll(item => item.SlotId == "Pockets");
        var newerPockets = AddItem(profile, new MongoId(InvalidPocketFix.UNHEARD_POCKETS), _equipmentId, "Pockets");
        EnableItem(modPockets, new MongoId(InvalidPocketFix.DEFAULT_POCKETS));
        Process(profile);

        Assert.That(Items(profile).Single(item => item.SlotId == "Pockets").Id, Is.EqualTo(newerPockets.Id));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void BuildsWithMissingItems_AreStored_AndRestored()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var builds = profile.UserBuildData!;
        builds.WeaponBuilds!.Add(
            new WeaponBuild
            {
                Id = new MongoId(),
                Name = "Weapon",
                Items = [new Item { Id = new MongoId(), Template = modItem }],
            }
        );
        builds.EquipmentBuilds!.Add(
            new EquipmentBuild
            {
                Id = new MongoId(),
                Name = "Equipment",
                Items = [new Item { Id = new MongoId(), Template = modItem }],
            }
        );
        builds.MagazineBuilds!.Add(
            new MagazineBuild
            {
                Id = new MongoId(),
                Name = "Magazine",
                Items = [null!, new MagazineTemplateAmmoItem { TemplateId = modItem }],
            }
        );

        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(reloaded.UserBuildData!.WeaponBuilds, Is.Empty);
        Assert.That(reloaded.UserBuildData.EquipmentBuilds, Is.Empty);
        Assert.That(reloaded.UserBuildData.MagazineBuilds, Is.Empty);

        EnableItem(modItem, RealPart);
        var reloadedAgain = SaveAndReload(reloaded);
        Process(reloadedAgain);

        Assert.That(reloadedAgain.UserBuildData!.WeaponBuilds!.Single().Name, Is.EqualTo("Weapon"));
        Assert.That(reloadedAgain.UserBuildData.EquipmentBuilds!.Single().Name, Is.EqualTo("Equipment"));
        Assert.That(reloadedAgain.UserBuildData.MagazineBuilds!.Single().Name, Is.EqualTo("Magazine"));
    }

    [Test]
    public void ItemInsuredWithMissingTrader_GetsItsInsuranceBack()
    {
        var profile = CreateProfile();
        var traderId = new MongoId();
        var gun = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 0));
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = traderId, ItemId = gun.Id });

        Process(profile);

        Assert.That(Pmc(profile).InsuredItems, Is.Empty);
        Assert.That(Items(profile), Does.Contain(gun));

        _traders[traderId] = _traders[Traders.PRAPOR];
        _addedTraders.Add(traderId);
        Process(profile);

        Assert.That(Pmc(profile).InsuredItems!.Single().TId, Is.EqualTo(traderId));
    }

    [Test]
    public void ReturningItem_KeepsInsuranceFromATraderThatIsStillMissing()
    {
        var profile = CreateProfile();
        var traderId = new MongoId();
        var modGun = new MongoId();
        var gun = AddItem(profile, modGun, _stashId, "hideout", Grid(0, 0));
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = traderId, ItemId = gun.Id });

        Process(profile);
        EnableItem(modGun, RealGun);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == gun.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Pmc(profile).InsuredItems, Is.Empty);

        _traders[traderId] = _traders[Traders.PRAPOR];
        _addedTraders.Add(traderId);
        Process(profile);

        Assert.That(Pmc(profile).InsuredItems!.Single().ItemId, Is.EqualTo(gun.Id));
    }

    [Test]
    public void ReturningTrader_KeepsInsuranceOfAnItemThatIsStillStored()
    {
        var profile = CreateProfile();
        var traderId = new MongoId();
        var modGun = new MongoId();
        EnableItem(modGun, RealGun);
        var gun = AddItem(profile, modGun, _stashId, "hideout", Grid(0, 0));
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = traderId, ItemId = gun.Id });

        Process(profile);
        _templates.Items.Remove(modGun);
        Process(profile);
        _traders[traderId] = _traders[Traders.PRAPOR];
        _addedTraders.Add(traderId);
        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(gun.Id));
        Assert.That(Pmc(profile).InsuredItems, Is.Empty);

        EnableItem(modGun, RealGun);
        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Contain(gun.Id));
        Assert.That(Pmc(profile).InsuredItems!.Single().TId, Is.EqualTo(traderId));
    }

    [Test]
    public void ModdedItemInHideoutSlot_EmptiesSlot_AndReturnsToTheStash()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var slotItem = new HideoutItem { Id = new MongoId(), Template = modItem };
        var slot = new HideoutSlot { LocationIndex = 0, Items = [slotItem] };
        Pmc(profile).Hideout!.Areas!.Add(new BotHideoutArea { Slots = [slot] });

        Process(profile);

        Assert.That(slot.Items, Is.Null);

        EnableItem(modItem, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == slotItem.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void FleaOfferWithModdedItem_IsCancelled_AndItemReturns()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var root = new Item
        {
            Id = new MongoId(),
            Template = modItem,
            ParentId = "hideout",
            SlotId = "hideout",
        };
        var child = new Item
        {
            Id = new MongoId(),
            Template = RealPart,
            ParentId = root.Id.ToString(),
            SlotId = "mod_muzzle",
        };
        Pmc(profile)
            .RagfairInfo!.Offers!.Add(
                new RagfairOffer
                {
                    Id = new MongoId(),
                    Items = [root, child],
                    User = new RagfairOfferUser { Id = profile.ProfileInfo!.ProfileId!.Value },
                }
            );

        Process(profile);

        Assert.That(Pmc(profile).RagfairInfo!.Offers, Is.Empty);

        EnableItem(modItem, RealGun);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == root.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == child.Id).ParentId, Is.EqualTo(root.Id.ToString()));
    }

    [Test]
    public void PartlySoldFleaOffers_ReturnOnlyTheUnsoldCopies_InStacksTheGameAccepts()
    {
        var profile = CreateProfile();
        var modRifle = new MongoId();
        var modAmmo = new MongoId();
        var userId = profile.ProfileInfo!.ProfileId!.Value;
        Pmc(profile)
            .RagfairInfo!.Offers!.AddRange([
                new RagfairOffer
                {
                    Id = new MongoId(),
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(),
                            Template = modRifle,
                            ParentId = "hideout",
                            SlotId = "hideout",
                            Upd = new Upd { StackObjectsCount = 5, OriginalStackObjectsCount = 5 },
                        },
                    ],
                    Quantity = 3,
                    SellInOnePiece = false,
                    User = new RagfairOfferUser { Id = userId },
                },
                new RagfairOffer
                {
                    Id = new MongoId(),
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(),
                            Template = modAmmo,
                            ParentId = "hideout",
                            SlotId = "hideout",
                            Upd = new Upd { StackObjectsCount = 150, OriginalStackObjectsCount = 150 },
                        },
                    ],
                    Quantity = 150,
                    SellInOnePiece = true,
                    User = new RagfairOfferUser { Id = userId },
                },
            ]);

        Process(profile);
        EnableItem(modRifle, RealPart);
        EnableItem(modAmmo, M995);
        Process(profile);

        var rifles = Items(profile).Where(item => item.Template == modRifle).ToList();
        var ammo = Items(profile).Where(item => item.Template == modAmmo).ToList();
        var ammoStackSize = _templates.Items[M995].Properties!.StackMaxSize;
        Assert.That(rifles.Select(item => item.Upd!.StackObjectsCount), Is.EqualTo(new double?[] { 1, 1, 1 }));
        Assert.That(ammo.Sum(item => item.Upd!.StackObjectsCount), Is.EqualTo(150));
        Assert.That(ammo.Select(item => item.Upd!.StackObjectsCount), Is.All.LessThanOrEqualTo(ammoStackSize));
        Assert.That(ammo, Has.Count.EqualTo((int)Math.Ceiling(150d / ammoStackSize)));
        Assert.That(rifles.Concat(ammo).Select(item => item.ParentId), Is.All.EqualTo(_stashId.ToString()));
        Assert.That(rifles.Concat(ammo).Select(item => item.Id).Distinct().Count(), Is.EqualTo(rifles.Count + ammo.Count));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void BtrDeliveryWithModdedItem_KeepsTheRest_AndItemReturns()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var parent = new MongoId().ToString();
        var modded = new Item
        {
            Id = new MongoId(),
            Template = modItem,
            ParentId = parent,
            SlotId = "hideout",
        };
        var vanilla = new Item
        {
            Id = new MongoId(),
            Template = RealPart,
            ParentId = parent,
            SlotId = "hideout",
        };
        profile.BtrDeliveryList!.Add(new BtrDelivery { Id = new MongoId(), Items = [modded, vanilla] });

        Process(profile);

        Assert.That(profile.BtrDeliveryList!.Single().Items!.Single().Id, Is.EqualTo(vanilla.Id));

        EnableItem(modItem, RealGun);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == modded.Id).ParentId, Is.EqualTo(_stashId.ToString()));
    }

    [Test]
    public void ScavInventory_DropsMissingItems_WithoutStoringThem()
    {
        var profile = CreateProfile();
        var scavItems = profile.CharacterData!.ScavData!.Inventory!.Items!;
        var scavStash = new Item { Id = new MongoId(), Template = RealStash };
        var modBackpack = new Item
        {
            Id = new MongoId(),
            Template = new MongoId(),
            ParentId = scavStash.Id.ToString(),
            SlotId = "hideout",
            Location = Grid(0, 0),
        };
        var loot = new Item
        {
            Id = new MongoId(),
            Template = RealGun,
            ParentId = modBackpack.Id.ToString(),
            SlotId = "main",
            Location = Grid(0, 0),
        };
        scavItems.AddRange([scavStash, modBackpack, loot]);

        Process(profile);

        Assert.That(scavItems.Single().Id, Is.EqualTo(scavStash.Id));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void SectionFromHandlerThatIsNotLoaded_Survives()
    {
        var profile = CreateProfile();
        profile.DisabledModdedContent = new Dictionary<string, JsonNode> { ["someDisabledMod"] = new JsonObject { ["kept"] = true } };

        Process(profile);

        Assert.That(profile.DisabledModdedContent!["someDisabledMod"]!["kept"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public void StoredContent_SurvivesProfileClone()
    {
        var profile = CreateProfile();
        AddItem(profile, new MongoId(), _stashId, "hideout", Grid(0, 0));

        Process(profile);
        var clone = _cloner.Clone(profile)!;

        Assert.That(clone.DisabledModdedContent!["storedItems"]!.AsArray(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Purge_DeletesMissingPieces_AndHandsBackTheRest()
    {
        var profile = CreateProfile();
        var gun = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 0));
        var barrel = AddItem(profile, new MongoId(), gun.Id, "mod_barrel");
        var muzzle = AddItem(profile, RealPart, barrel.Id, "mod_muzzle");
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = Traders.PRAPOR, ItemId = gun.Id });

        Process(profile);
        _coreConfig.Fixes.PurgeDisabledModdedContent = true;
        Process(profile);

        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(barrel.Id));
        Assert.That(Items(profile).Single(item => item.Id == gun.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == muzzle.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Pmc(profile).InsuredItems!.Single().ItemId, Is.EqualTo(gun.Id));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void Purge_KeepsValidContentsOfContainersFromStoredMail()
    {
        var profile = CreateProfile();
        var traderId = new MongoId();
        var mailStash = new MongoId();
        var firstGrid = _templates.Items[_realBackpack].Properties!.Grids!.First().Name;
        var backpack = new Item
        {
            Id = new MongoId(),
            Template = _realBackpack,
            ParentId = mailStash.ToString(),
            SlotId = "main",
        };
        var loot = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.MONEY_ROUBLES,
            ParentId = backpack.Id.ToString(),
            SlotId = firstGrid,
            Location = Grid(0, 0),
        };
        var modded = new Item
        {
            Id = new MongoId(),
            Template = new MongoId(),
            ParentId = backpack.Id.ToString(),
            SlotId = firstGrid,
            Location = Grid(1, 0),
        };
        profile.DialogueRecords![traderId] = new Dialogue
        {
            Id = traderId,
            Type = MessageType.NpcTraderMessage,
            Messages =
            [
                new Message
                {
                    Id = new MongoId(),
                    UserId = traderId,
                    DateTime = TimeNow(),
                    MaxStorageTime = 604800,
                    HasRewards = true,
                    Items = new MessageItems { Stash = mailStash, Data = [backpack, loot, modded] },
                },
            ],
        };

        Process(profile);
        _coreConfig.Fixes.PurgeDisabledModdedContent = true;
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == backpack.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == loot.Id).ParentId, Is.EqualTo(backpack.Id.ToString()));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(modded.Id));
    }

    [Test]
    public void RescuedLoot_KeepsInsurance_ButLeavesQuickSlots()
    {
        var profile = CreateProfile();
        var backpack = AddItem(profile, new MongoId(), _stashId, "hideout", Grid(0, 0));
        var firstGrid = _templates.Items[_realBackpack].Properties!.Grids!.First().Name;
        var loot = AddItem(profile, RealGun, backpack.Id, firstGrid, Grid(0, 0));
        Pmc(profile).InsuredItems!.Add(new InsuredItem { TId = Traders.PRAPOR, ItemId = loot.Id });
        Pmc(profile).Inventory!.FastPanel!["Item4"] = loot.Id;

        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == loot.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Pmc(profile).InsuredItems!.Single().ItemId, Is.EqualTo(loot.Id));
        Assert.That(Pmc(profile).Inventory!.FastPanel, Is.Empty);
    }

    [Test]
    public void ModdedPartOnMannequin_StoresOnlyThatWeapon()
    {
        var profile = CreateProfile();
        var modScope = new MongoId();
        var areaStash = new Item { Id = new MongoId(), Template = RealStash };
        Items(profile).Add(areaStash);
        var mannequin = AddItem(profile, RealInventory, areaStash.Id, "Mannequin_1");
        var mannequinPockets = AddItem(profile, new MongoId(InvalidPocketFix.DEFAULT_POCKETS), mannequin.Id, "Pockets");
        var armour = AddItem(profile, RealPart, mannequin.Id, "ArmorVest");
        var gun = AddItem(profile, RealGun, mannequin.Id, "FirstPrimaryWeapon");
        var scope = AddItem(profile, modScope, gun.Id, "mod_scope");

        Process(profile);

        Assert.That(
            Items(profile).Select(item => item.Id),
            Does.Contain(mannequin.Id).And.Contain(mannequinPockets.Id).And.Contain(armour.Id).And.Not.Contain(gun.Id)
        );
        Assert.That(Items(profile).Single(item => item.Id == mannequinPockets.Id).ParentId, Is.EqualTo(mannequin.Id.ToString()));

        EnableItem(modScope, RealPart);
        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == gun.Id).ParentId, Is.EqualTo(mannequin.Id.ToString()));
        Assert.That(Items(profile).Single(item => item.Id == scope.Id).ParentId, Is.EqualTo(gun.Id.ToString()));
    }

    [Test]
    public async Task Wipe_DropsStoredContent_ButKeepsCompletedAchievements()
    {
        var profile = CreateProfile();
        var sessionId = profile.ProfileInfo!.ProfileId!.Value;
        var modAchievement = new MongoId();
        AddItem(profile, new MongoId(), _stashId, "hideout", Grid(0, 0));
        Pmc(profile).Achievements = new Dictionary<MongoId, long> { [modAchievement] = 1700000000 };
        Process(profile);
        Assert.That(profile.DisabledModdedContent!.Keys, Is.EquivalentTo(new[] { "storedItems", "achievements" }));

        var request = new ProfileCreateRequestData
        {
            Side = "Usec",
            Nickname = "WipeTest",
            HeadId = _templates.Customization.Keys.First(),
            VoiceId = _templates.Customization.Keys.First(),
        };

        try
        {
            await DI.GetInstance().GetService<CreateProfileService>().CreateProfile(sessionId, request);
            var wiped = _saveServer.GetProfile(sessionId);

            Assert.That(wiped.DisabledModdedContent!.Keys, Is.EquivalentTo(new[] { "achievements" }));
            Assert.That(wiped.DisabledModdedContent["achievements"]!["completed"]!.AsObject(), Does.ContainKey(modAchievement.ToString()));
        }
        finally
        {
            _saveServer.RemoveProfile(sessionId);
        }
    }

    [Test]
    public async Task Prestige_CarriesStoredUnlocksAndMasteringOver_AndDropsTheRest()
    {
        var profile = CreateProfile();
        var sessionId = profile.ProfileInfo!.ProfileId!.Value;
        var modUnlock = new MongoId();
        Pmc(profile).Skills = new Skills { Common = [], Mastering = [new MasterySkill { Id = "ModGun", Progress = 1000 }] };
        profile.CustomisationUnlocks!.Add(
            new CustomisationStorage
            {
                Id = modUnlock,
                Source = "achievement",
                Type = "suite",
            }
        );
        AddItem(profile, new MongoId(), _stashId, "hideout", Grid(0, 0));
        Pmc(profile).Stats = DI.GetInstance().GetService<ProfileHelper>().GetDefaultCounters();
        Process(profile);

        var request = new ProfileCreateRequestData
        {
            Side = "Usec",
            Nickname = "PrestigeTest",
            HeadId = _templates.Customization.Keys.First(),
            VoiceId = _templates.Customization.Keys.First(),
            SptForcePrestigeLevel = 1,
        };

        try
        {
            await DI.GetInstance().GetService<CreateProfileService>().CreateProfile(sessionId, request);
            var prestiged = _saveServer.GetProfile(sessionId);

            Assert.That(prestiged.DisabledModdedContent!.Keys, Is.EquivalentTo(new[] { "customisation", "mastering" }));

            EnableCustomisation(modUnlock);
            _globals.Configuration.Mastering = [.. _originalMastering, _originalMastering[0] with { Name = "ModGun" }];
            Process(prestiged);

            var transferMultiplier = _templates.Prestige.Elements![0].TransferConfigs.MasteringConfig.TransferMultiplier;
            Assert.That(prestiged.CustomisationUnlocks!.Select(unlock => unlock.Id), Does.Contain(modUnlock));
            Assert.That(
                Pmc(prestiged).Skills!.Mastering!.Single(mastery => mastery.Id == "ModGun").Progress,
                Is.EqualTo(1000 * (1 - transferMultiplier)).Within(0.01)
            );
        }
        finally
        {
            _saveServer.RemoveProfile(sessionId);
        }
    }

    [Test]
    public void PrestigeWithoutWipe_KeepsTheStoredOutfit()
    {
        var profile = CreateProfile();
        var modBody = new MongoId();
        var modUnlock = new MongoId();
        Pmc(profile).Customization!.Body = modBody;
        Pmc(profile).Stats = DI.GetInstance().GetService<ProfileHelper>().GetDefaultCounters();
        Pmc(profile).Prestige = [];
        profile.CustomisationUnlocks!.Add(
            new CustomisationStorage
            {
                Id = modUnlock,
                Source = "achievement",
                Type = "suite",
            }
        );
        Process(profile);

        DI.GetInstance()
            .GetService<PrestigeHelper>()
            .ProcessPendingPrestige(_cloner.Clone(profile)!, profile, new PendingPrestige { PrestigeLevel = 1 });
        EnableCustomisation(modBody);
        EnableCustomisation(modUnlock);
        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.EqualTo(modBody));
        Assert.That(profile.CustomisationUnlocks!.Select(unlock => unlock.Id), Does.Contain(modUnlock));
    }

    [Test]
    public void Purge_RestoresContentWhoseModCameBack_BeforeGivingUpOnTheRest()
    {
        var profile = CreateProfile();
        var returningTrader = new MongoId();
        var goneTrader = new MongoId();
        Pmc(profile).TradersInfo![returningTrader] = new TraderInfo { LoyaltyLevel = 2 };
        Pmc(profile).TradersInfo![goneTrader] = new TraderInfo { LoyaltyLevel = 3 };

        Process(profile);
        _traders[returningTrader] = _traders[Traders.PRAPOR];
        _addedTraders.Add(returningTrader);
        _coreConfig.Fixes.PurgeDisabledModdedContent = true;
        Process(profile);

        Assert.That(Pmc(profile).TradersInfo![returningTrader].LoyaltyLevel, Is.EqualTo(2));
        Assert.That(Pmc(profile).TradersInfo, Does.Not.ContainKey(goneTrader));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void BrokenRepeatable_IsDroppedWithItsProgress_NotStored()
    {
        var profile = CreateProfile();
        var repeatableId = new MongoId();
        var counterId = new MongoId();
        var questJson = JsonNode.Parse(_jsonUtil.Serialize(_templates.Quests.Values.First())!)!.AsObject();
        questJson["_id"] = repeatableId.ToString();
        questJson["traderId"] = new MongoId().ToString();
        questJson["changeCost"] = new JsonArray();
        var repeatable = _jsonUtil.Deserialize<RepeatableQuest>(questJson.ToJsonString())!;
        Pmc(profile).RepeatableQuests!.Add(new PmcDataRepeatableQuest { ChangeRequirement = [], ActiveQuests = [repeatable] });
        Pmc(profile)
            .Quests!.Add(
                new QuestStatus
                {
                    QId = repeatableId,
                    StartTime = 1,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        Pmc(profile).TaskConditionCounters![counterId] = new TaskConditionCounter { Id = counterId, SourceId = repeatableId };

        Process(profile);

        Assert.That(Pmc(profile).RepeatableQuests!.Single().ActiveQuests, Is.Empty);
        Assert.That(Pmc(profile).Quests, Is.Empty);
        Assert.That(Pmc(profile).TaskConditionCounters, Is.Empty);
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void RepeatableRequiringMissingItem_IsDropped_AndTheOthersStay()
    {
        var profile = CreateProfile();
        var modItem = new MongoId().ToString();
        var handover = CreateRepeatable(new JsonObject { ["conditionType"] = "HandoverItem", ["target"] = new JsonArray(modItem) });
        var kills = CreateRepeatable(
            new JsonObject
            {
                ["conditionType"] = "CounterCreator",
                ["counter"] = new JsonObject
                {
                    ["id"] = new MongoId().ToString(),
                    ["conditions"] = new JsonArray(
                        new JsonObject
                        {
                            ["conditionType"] = "Kills",
                            ["target"] = "AnyPmc",
                            ["weapon"] = new JsonArray(modItem),
                        }
                    ),
                },
            }
        );
        var vanilla = CreateRepeatable(new JsonObject { ["conditionType"] = "HandoverItem", ["target"] = new JsonArray(RealGun.ToString()) });
        Pmc(profile).RepeatableQuests!.Add(new PmcDataRepeatableQuest { ChangeRequirement = [], ActiveQuests = [handover, kills, vanilla] });

        Process(profile);

        Assert.That(Pmc(profile).RepeatableQuests!.Single().ActiveQuests!.Select(quest => quest.Id), Is.EqualTo(new[] { vanilla.Id }));
    }

    [Test]
    public void BrokenScavAndInactiveRepeatables_AreDroppedEverywhere()
    {
        var profile = CreateProfile();
        var modItem = new MongoId().ToString();
        var scavQuest = CreateRepeatable(new JsonObject { ["conditionType"] = "HandoverItem", ["target"] = new JsonArray(modItem) });
        var inactive = CreateRepeatable(new JsonObject { ["conditionType"] = "HandoverItem", ["target"] = new JsonArray(modItem) });
        Pmc(profile)
            .RepeatableQuests!.Add(
                new PmcDataRepeatableQuest
                {
                    ChangeRequirement = new Dictionary<MongoId, ChangeRequirement>
                    {
                        [scavQuest.Id] = new ChangeRequirement { ChangeCost = [], ChangeStandingCost = 0 },
                    },
                    ActiveQuests = [scavQuest],
                    InactiveQuests = [inactive],
                }
            );
        foreach (var character in new[] { Pmc(profile), profile.CharacterData!.ScavData! })
        {
            character.Quests ??= [];
            character.Quests.Add(
                new QuestStatus
                {
                    QId = scavQuest.Id,
                    StartTime = 1,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        }

        Pmc(profile)
            .Quests!.Add(
                new QuestStatus
                {
                    QId = inactive.Id,
                    StartTime = 1,
                    Status = QuestStatusEnum.Fail,
                    StatusTimers = [],
                }
            );

        Process(profile);

        var repeatables = Pmc(profile).RepeatableQuests!.Single();
        Assert.That(repeatables.ActiveQuests, Is.Empty);
        Assert.That(repeatables.InactiveQuests, Is.Empty);
        Assert.That(repeatables.ChangeRequirement, Is.Empty);
        Assert.That(Pmc(profile).Quests, Is.Empty);
        Assert.That(profile.CharacterData.ScavData.Quests, Is.Empty);
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingMasteringGroup_KeepsProgress_UntilItReturns()
    {
        var profile = CreateProfile();
        var vanillaGroup = _originalMastering[0].Name;
        Pmc(profile).Skills = new Skills
        {
            Common = [],
            Mastering = [new MasterySkill { Id = "ModGun", Progress = 750 }, new MasterySkill { Id = vanillaGroup, Progress = 100 }],
        };

        Process(profile);

        Assert.That(Pmc(profile).Skills!.Mastering!.Select(mastery => mastery.Id), Is.EqualTo(new[] { vanillaGroup }));

        _globals.Configuration.Mastering = [.. _originalMastering, _originalMastering[0] with { Name = "ModGun" }];
        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(Pmc(reloaded).Skills!.Mastering!.Single(mastery => mastery.Id == "ModGun").Progress, Is.EqualTo(750));
        Assert.That(reloaded.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingStash_IsReplacedWithTheHideoutLevelStash_AndHoldsWhatDoesNotFitUntilItReturns()
    {
        var profile = CreateProfile();
        var modStash = new MongoId();
        Items(profile).Single(item => item.Id == _stashId).Template = modStash;
        Pmc(profile).Hideout!.Areas = [new BotHideoutArea { Type = HideoutAreas.Stash, Level = 2 }];
        var near = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 0));
        var far = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 60));

        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == _stashId).Template, Is.EqualTo(ItemTpl.STASH_LEFT_BEHIND_STASH_10X40));
        Assert.That(Items(profile), Does.Contain(near));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(far.Id));

        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(Items(reloaded).Select(item => item.Id), Does.Not.Contain(far.Id));

        EnableItem(modStash, ItemTpl.STASH_EDGE_OF_DARKNESS_STASH_10X68);
        reloaded = SaveAndReload(reloaded);
        Process(reloaded);

        var restored = Items(reloaded).Single(item => item.Id == far.Id);
        Assert.That(Items(reloaded).Single(item => item.Id == _stashId).Template, Is.EqualTo(modStash));
        Assert.That(restored.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(restored.GetParsedLocation()!.Y, Is.EqualTo(60));
        Assert.That(reloaded.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void ReplacedStash_Purge_PutsHeldItemsInFreeStashSpace()
    {
        _coreConfig.Fixes.PurgeDisabledModdedContent = true;
        var profile = CreateProfile();
        Items(profile).Single(item => item.Id == _stashId).Template = new MongoId();
        var far = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 60));

        Process(profile);

        var placed = Items(profile).Single(item => item.Id == far.Id);
        Assert.That(Items(profile).Single(item => item.Id == _stashId).Template, Is.EqualTo(ItemTpl.STASH_STANDARD_STASH_10X30));
        Assert.That(placed.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(placed.GetParsedLocation()!.Y, Is.LessThan(30));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void HeldGunWithAMissingPart_Purge_PutsWhatIsLeftInFreeStashSpace()
    {
        var profile = CreateProfile();
        Items(profile).Single(item => item.Id == _stashId).Template = new MongoId();
        var gun = AddItem(profile, RealGun, _stashId, "hideout", Grid(0, 60));
        var modScope = AddItem(profile, new MongoId(), gun.Id, "mod_scope");

        Process(profile);
        _coreConfig.Fixes.PurgeDisabledModdedContent = true;
        Process(profile);

        var placed = Items(profile).Single(item => item.Id == gun.Id);
        Assert.That(placed.ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(placed.GetParsedLocation()!.Y, Is.LessThan(30));
        Assert.That(Items(profile).Select(item => item.Id), Does.Not.Contain(modScope.Id));
        Assert.That(Items(profile).Where(item => item.ParentId == _sortingTableId.ToString()), Is.Empty);
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void FullStashOfRealBuilds_IsLeftAlone()
    {
        var profile = CreateProfile();
        Items(profile).Single(item => item.Id == _stashId).Template = UnheardStash;
        AddBuild(profile, M4, _stashId, "hideout", Grid(6, 50, ItemRotation.Vertical), M4Build());
        var itemsCase = AddItem(profile, ItemsCase, _stashId, "hideout", Grid(0, 0));
        AddBuild(profile, Slick, itemsCase.Id, "main", Grid(3, 7), SlickBuild());
        AddItem(profile, M995, _stashId, "hideout", Grid(9, 71));
        var itemCount = Items(profile).Count;

        Process(profile);

        Assert.That(Items(profile), Has.Count.EqualTo(itemCount));
        Assert.That(MailTexts(profile), Is.Empty);
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void UpdateRemovingAHandguardSlot_TakesOffThatMountWithItsLight_AndLeavesTheRestOfTheGun()
    {
        var profile = CreateProfile();
        var m4 = AddBuild(profile, M4, _stashId, "hideout", Grid(6, 10, ItemRotation.Vertical), M4Build());
        var handguard = ReplaceItem(MlokHandguard);
        handguard.Properties!.Slots = handguard.Properties.Slots!.Where(slot => slot.Name != "mod_mount_001").ToList();

        Process(profile);

        var mount = Items(profile).Single(item => item.Template == CantileverMount && item.ParentId == _stashId.ToString());
        Assert.That(Items(profile).Single(item => item.Template == Peq15).ParentId, Is.EqualTo(mount.Id.ToString()));
        Assert.That(Items(profile).Single(item => item.Template == CantileverMount && item.Id != mount.Id).SlotId, Is.EqualTo("mod_mount_000"));
        Assert.That(Items(profile).Single(item => item.Template == MlokHandguard).SlotId, Is.EqualTo("mod_handguard"));
        Assert.That(Items(profile).Single(item => item.Id == m4.Id).GetParsedLocation()!.Y, Is.EqualTo(10));
        Assert.That(MailTexts(profile).Single(), Does.Contain("Moved because it no longer fits"));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void UpdateRemovingArmourSlots_TakesThePlateOff_AndDropsTheBuiltInPadding()
    {
        var profile = CreateProfile();
        var itemsCase = AddItem(profile, ItemsCase, _stashId, "hideout", Grid(0, 0));
        var slick = AddBuild(profile, Slick, itemsCase.Id, "main", Grid(3, 7), SlickBuild());
        var armour = ReplaceItem(Slick);
        armour.Properties!.Slots = armour.Properties.Slots!.Where(slot => slot.Name is not ("Back_plate" or "Soft_armor_back")).ToList();

        Process(profile);

        var stillMounted = Items(profile).Where(item => item.ParentId == slick.Id.ToString()).Select(item => item.SlotId);
        Assert.That(stillMounted, Is.EquivalentTo(new[] { "Front_plate", "Soft_armor_front" }));
        Assert.That(Items(profile).Count(item => item.Template == KibaArmsPlate && item.ParentId == _stashId.ToString()), Is.EqualTo(1));
        Assert.That(Items(profile).Any(item => item.Template == SlickSoftArmourBack), Is.False);
    }

    [Test]
    public void ContainerWhoseGridShrankInAnUpdate_RepacksWhatNoLongerFitsIntoItsFreeCells()
    {
        var profile = CreateProfile();
        var itemsCase = AddItem(profile, ItemsCase, _stashId, "hideout", Grid(0, 0));
        var slick = AddBuild(profile, Slick, itemsCase.Id, "main", Grid(3, 7), SlickBuild());
        var round = AddItem(profile, M995, itemsCase.Id, "main", Grid(0, 0));
        ReplaceItem(ItemsCase).Properties!.Grids!.First().Properties!.CellsV = 8;

        Process(profile);

        var repacked = Items(profile).Single(item => item.Id == slick.Id);
        var slickSize = _inventoryHelper.GetItemSizeFromHash(Slick, slick.Id, Items(profile).GetInventoryItemHash());
        Assert.That(repacked.ParentId, Is.EqualTo(itemsCase.Id.ToString()));
        Assert.That(repacked.GetParsedLocation()!.Y + slickSize.Height, Is.LessThanOrEqualTo(8));
        Assert.That(Items(profile).Count(item => item.ParentId == slick.Id.ToString()), Is.EqualTo(4));
        Assert.That(Items(profile).Single(item => item.Id == round.Id).GetParsedLocation()!.Y, Is.EqualTo(0));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void FullContainerWhoseGridShrank_SendsWhatNoLongerFitsToFreeStashSpace()
    {
        var profile = CreateProfile();
        var itemsCase = AddItem(profile, ItemsCase, _stashId, "hideout", Grid(0, 0));
        var slick = AddBuild(profile, Slick, itemsCase.Id, "main", Grid(3, 7), SlickBuild());
        var grid = ReplaceItem(ItemsCase).Properties!.Grids!.First().Properties!;
        for (var column = 0; column < grid.CellsH; column++)
        {
            for (var row = 0; row < 7; row++)
            {
                AddItem(profile, M995, itemsCase.Id, "main", Grid(column, row));
            }
        }

        grid.CellsV = 8;

        Process(profile);

        Assert.That(Items(profile).Single(item => item.Id == slick.Id).ParentId, Is.EqualTo(_stashId.ToString()));
        Assert.That(Items(profile).Count(item => item.ParentId == slick.Id.ToString()), Is.EqualTo(4));
        Assert.That(Items(profile).Count(item => item.ParentId == itemsCase.Id.ToString()), Is.EqualTo(grid.CellsH * 7));
    }

    [Test]
    public void BackpacksEnlargedByARemovedMod_ArePackedBackInOneLoad()
    {
        var profile = CreateProfile();
        var outer = AddItem(profile, RaidBackpack, _stashId, "hideout", Grid(0, 0));
        var inner = AddItem(profile, RaidBackpack, outer.Id, "main", Grid(0, 4));
        var slick = AddBuild(profile, Slick, inner.Id, "main", Grid(3, 7), SlickBuild());

        Process(profile);
        var mailCount = MailTexts(profile).Count;
        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(Items(reloaded).Single(item => item.Id == inner.Id).ParentId, Is.EqualTo(outer.Id.ToString()));
        Assert.That(Items(reloaded).Single(item => item.Id == slick.Id).ParentId, Is.EqualTo(inner.Id.ToString()));
        Assert.That(Items(reloaded).Count(item => item.ParentId == slick.Id.ToString()), Is.EqualTo(4));
        Assert.That(MailTexts(reloaded), Has.Count.EqualTo(mailCount));
    }

    [Test]
    public void BiggerStashModRemovedWithAWeaponMod_HoldsEverythingPastTheEdge_UntilBothReturn()
    {
        var profile = CreateProfile();
        Items(profile).Single(item => item.Id == _stashId).Template = ItemTpl.STASH_EDGE_OF_DARKNESS_STASH_10X68;
        var m4 = AddBuild(profile, M4, _stashId, "hideout", Grid(0, 0, ItemRotation.Vertical), M4Build());
        var m4Length = _inventoryHelper.GetItemSizeFromHash(M4, m4.Id, Items(profile).GetInventoryItemHash()).Width;
        var straddlingRow = 68 - m4Length + 1;
        m4.Location = Grid(6, straddlingRow, ItemRotation.Vertical);
        var modGun = new MongoId();
        var aek = AddItem(profile, modGun, _stashId, "hideout", Grid(0, 70));
        var round = AddItem(profile, M995, _stashId, "hideout", Grid(9, 71));

        Process(profile);
        EnableItem(modGun, RealGun);
        var reloaded = SaveAndReload(profile);
        Process(reloaded);

        Assert.That(Items(reloaded).Select(item => item.Id), Does.Not.Contain(m4.Id).And.Not.Contain(aek.Id).And.Not.Contain(round.Id));
        Assert.That(Items(reloaded).Where(item => item.ParentId == _sortingTableId.ToString()), Is.Empty);

        ReplaceItem(ItemTpl.STASH_EDGE_OF_DARKNESS_STASH_10X68).Properties!.Grids!.First().Properties!.CellsV = 72;
        reloaded = SaveAndReload(reloaded);
        Process(reloaded);

        Assert.That(Items(reloaded).Single(item => item.Id == m4.Id).GetParsedLocation()!.Y, Is.EqualTo(straddlingRow));
        Assert.That(Items(reloaded).Count(item => item.ParentId == m4.Id.ToString()), Is.EqualTo(M4Build().Length));
        Assert.That(Items(reloaded).Single(item => item.Id == aek.Id).GetParsedLocation()!.Y, Is.EqualTo(70));
        Assert.That(Items(reloaded).Single(item => item.Id == round.Id).GetParsedLocation()!.Y, Is.EqualTo(71));
        Assert.That(reloaded.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingAchievement_KeepsCompletionAndProgress_UntilItReturns()
    {
        var profile = CreateProfile();
        var completedId = new MongoId();
        var inProgressId = new MongoId();
        var counterId = new MongoId();
        Pmc(profile).Achievements = new Dictionary<MongoId, long> { [completedId] = 123 };
        Pmc(profile).TaskConditionCounters![counterId] = new TaskConditionCounter
        {
            Id = counterId,
            SourceId = inProgressId,
            Value = 7,
        };

        Process(profile);

        Assert.That(Pmc(profile).Achievements, Is.Empty);
        Assert.That(Pmc(profile).TaskConditionCounters, Is.Empty);

        var existing = _templates.Achievements[0];
        _templates.Achievements.Add(existing with { Id = completedId });
        _templates.Achievements.Add(existing with { Id = inProgressId });
        try
        {
            Process(profile);
        }
        finally
        {
            _templates.Achievements.RemoveAll(achievement => achievement.Id == completedId || achievement.Id == inProgressId);
        }

        Assert.That(Pmc(profile).Achievements![completedId], Is.EqualTo(123));
        Assert.That(Pmc(profile).TaskConditionCounters![counterId].Value, Is.EqualTo(7));
        Assert.That(profile.DisabledModdedContent, Is.Null);
    }

    [Test]
    public void MissingMannequinPose_IsRemoved_AndRestored()
    {
        var profile = CreateProfile();
        var mannequinId = new MongoId();
        var modPose = new MongoId();
        Pmc(profile).Hideout!.MannequinPoses = new Dictionary<MongoId, MongoId> { [mannequinId] = modPose };

        Process(profile);

        Assert.That(Pmc(profile).Hideout!.MannequinPoses, Is.Empty);

        EnableCustomisation(modPose);
        Process(profile);

        Assert.That(Pmc(profile).Hideout!.MannequinPoses![mannequinId], Is.EqualTo(modPose));
    }

    [Test]
    public void EditionWithoutTemplate_StillSwapsMissingOutfitToDefault()
    {
        var profile = CreateProfile();
        profile.ProfileInfo!.Edition = "SomeDisabledModEdition";
        Pmc(profile).Customization!.Body = new MongoId();

        Process(profile);

        Assert.That(Pmc(profile).Customization!.Body, Is.Not.Null);
        Assert.That(_templates.Customization, Does.ContainKey(Pmc(profile).Customization!.Body!.Value));
    }

    [Test]
    public void ProfileLoadedAtRuntime_IsProcessed()
    {
        var profile = CreateProfile();
        var modded = AddItem(profile, new MongoId(), _stashId, "hideout", Grid(0, 0));
        _service.OnLoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        AddItem(profile, new MongoId(), _stashId, "hideout", Grid(1, 0));
        Items(profile).Remove(modded);
        var router = DI.GetInstance().GetService<DisabledModdedContentSaveLoadRouter>();

        router.HandleLoad(profile);

        Assert.That(_service.HasProcessedStartupProfiles, Is.True);
        Assert.That(Items(profile).Count(item => item.ParentId == _stashId.ToString()), Is.Zero);
    }

    [Test]
    public void SummaryMail_SaysWhatHappenedByCategory()
    {
        var profile = CreateProfile();
        var modItem = new MongoId();
        var questId = new MongoId();
        var craftId = new MongoId();
        AddItem(profile, modItem, _stashId, "hideout", Grid(0, 0));
        Pmc(profile)
            .Quests!.Add(
                new QuestStatus
                {
                    QId = questId,
                    StartTime = 1,
                    Status = QuestStatusEnum.Started,
                    StatusTimers = [],
                }
            );
        Pmc(profile).Hideout!.Production![craftId] = new Production { RecipeId = craftId };

        Process(profile);

        var storedMail = MailTexts(profile).Last();
        Assert.That(storedMail, Does.Contain("newer game version"));
        Assert.That(storedMail, Does.Contain("Put away until it is available again: Items: 1, Quests: 1."));
        Assert.That(storedMail, Does.Contain("Removed because it could not be kept: Hideout crafts: 1."));
        Assert.That(storedMail, Does.Not.Contain("sorting table"));

        EnableItem(modItem, RealPart);
        Process(profile);

        var restoredMail = MailTexts(profile).Last();
        Assert.That(restoredMail, Is.EqualTo("Back in your profile: Items: 1."));
    }

    [Test]
    public void Prerequisites_SortFirst_AndCyclesThrow()
    {
        object[] sorted = new object[] { new SortB(), new SortA() }
            .SortByPrerequisites(GetSortPrerequisites)
            .ToArray();

        Assert.That(sorted[0], Is.TypeOf<SortA>());
        Assert.That(
            () => new object[] { new CycleA(), new CycleB() }.SortByPrerequisites(GetSortPrerequisites),
            Throws.InvalidOperationException
        );
    }

    private static IEnumerable<Type> GetSortPrerequisites(object item)
    {
        return item switch
        {
            SortB => [typeof(SortA)],
            CycleA => [typeof(CycleB)],
            CycleB => [typeof(CycleA)],
            _ => [],
        };
    }

    private sealed class SortA;

    private sealed class SortB;

    private sealed class CycleA;

    private sealed class CycleB;

    private RepeatableQuest CreateRepeatable(JsonObject objective)
    {
        objective["id"] = new MongoId().ToString();
        objective["dynamicLocale"] = false;
        var questJson = JsonNode.Parse(_jsonUtil.Serialize(_templates.Quests.Values.First())!)!.AsObject();
        questJson["_id"] = new MongoId().ToString();
        questJson["traderId"] = Traders.PRAPOR.ToString();
        questJson["changeCost"] = new JsonArray();
        questJson["conditions"]!["AvailableForFinish"] = new JsonArray(objective);

        return _jsonUtil.Deserialize<RepeatableQuest>(questJson.ToJsonString())!;
    }

    private void Process(SptProfile profile)
    {
        _service.ProcessProfile(profile.ProfileInfo!.ProfileId!.Value, profile);
        Assert.That(profile.ProfileInfo.InvalidOrUnloadableProfile, Is.Not.True);
    }

    private SptProfile SaveAndReload(SptProfile profile)
    {
        var reloaded = _jsonUtil.Deserialize<SptProfile>(_jsonUtil.Serialize(profile))!;
        _saveServer.RemoveProfile(profile.ProfileInfo!.ProfileId!.Value);
        _saveServer.AddProfile(reloaded);

        return reloaded;
    }

    private static List<string> MailTexts(SptProfile profile)
    {
        return profile
            .DialogueRecords!.Values.SelectMany(dialogue => dialogue.Messages ?? [])
            .OrderBy(message => message.DateTime)
            .Select(message => message.Text ?? string.Empty)
            .Where(text => text.Length > 0)
            .ToList();
    }

    private static JsonObject CustomisationJson(string part, MongoId customisationId)
    {
        return new JsonObject
        {
            ["characters"] = new JsonObject
            {
                ["pmc"] = new JsonObject
                {
                    ["Info"] = new JsonObject { ["Side"] = "Usec" },
                    ["Customization"] = new JsonObject { [part] = customisationId.ToString() },
                },
            },
        };
    }

    private void EnableCustomisation(MongoId customisationId)
    {
        _templates.Customization[customisationId] = _templates.Customization.Values.First();
        _addedCustomisation.Add(customisationId);
    }

    private void EnableItem(MongoId template, MongoId copyFrom)
    {
        _templates.Items[template] = _templates.Items[copyFrom];
        _addedItems.Add(template);
    }

    private static long TimeNow()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private static PmcData Pmc(SptProfile profile)
    {
        return profile.CharacterData!.PmcData!;
    }

    private static List<Item> Items(SptProfile profile)
    {
        return Pmc(profile).Inventory!.Items!;
    }

    private static ItemLocation Grid(int x, int y, ItemRotation rotation = ItemRotation.Horizontal)
    {
        return new ItemLocation
        {
            X = x,
            Y = y,
            R = rotation,
        };
    }

    private static Item AddBuild(SptProfile profile, MongoId template, MongoId parent, string slot, ItemLocationOrIndex? location, Part[] parts)
    {
        var root = AddItem(profile, template, parent, slot, location);
        AddParts(profile, root, parts);

        return root;
    }

    private static void AddParts(SptProfile profile, Item parent, Part[] parts)
    {
        foreach (var part in parts)
        {
            AddParts(profile, AddItem(profile, part.Template, parent.Id, part.Slot), part.Children);
        }
    }

    private static Part[] M4Build()
    {
        return
        [
            new Part("mod_magazine", new MongoId("59c1383d86f774290a37e0ca"), new Part("cartridges", M995)),
            new Part("mod_pistol_grip", new MongoId("652911675ae2ae97b80fdf3c")),
            new Part(
                "mod_reciever",
                new MongoId("5c0e2f26d174af02a9625114"),
                new Part("mod_scope", new MongoId("57c69dd424597774c03b7bbc"), new Part("mod_scope", new MongoId("618ba27d9008e4636a67f61d"))),
                new Part(
                    "mod_barrel",
                    new MongoId("5d440b9fa4b93601354d480c"),
                    new Part("mod_muzzle", new MongoId("5943ee5a86f77413872d25ec")),
                    new Part("mod_gas_block", new MongoId("5d00ec68d7ad1a04a067e5be"))
                ),
                new Part(
                    "mod_handguard",
                    MlokHandguard,
                    new Part("mod_mount_000", CantileverMount),
                    new Part("mod_mount_001", CantileverMount, new Part("mod_tactical", Peq15)),
                    new Part("mod_mount_002", new MongoId("6269545d0e57f218e4548ca2")),
                    new Part("mod_foregrip", new MongoId("57cffcd624597763133760c5")),
                    new Part("mod_sight_front", new MongoId("5c17804b2e2216152006c02f"))
                ),
                new Part("mod_sight_rear", new MongoId("5bb20e49d4351e3bac1212de"))
            ),
            new Part("mod_stock", new MongoId("5947eab886f77475961d96c5")),
            new Part("mod_charge", new MongoId("651bf5617b3b552ef6712cb7")),
            new Part("patron_in_weapon", M995),
        ];
    }

    private static Part[] SlickBuild()
    {
        return
        [
            new Part("Front_plate", KibaArmsPlate),
            new Part("Back_plate", KibaArmsPlate),
            new Part("Soft_armor_front", SlickSoftArmourFront),
            new Part("Soft_armor_back", SlickSoftArmourBack),
        ];
    }

    private TemplateItem ReplaceItem(MongoId template)
    {
        var original = _templates.Items[template];
        _replacedItems.TryAdd(template, original);
        var copy = _cloner.Clone(original)!;
        _templates.Items[template] = copy;

        return copy;
    }

    private sealed record Part(string Slot, MongoId Template, params Part[] Children);

    private static Item AddItem(SptProfile profile, MongoId template, MongoId parent, string? slot, ItemLocationOrIndex? location = null)
    {
        var item = new Item
        {
            Id = new MongoId(),
            Template = template,
            ParentId = parent.ToString(),
            SlotId = slot,
            Location = location,
        };
        Items(profile).Add(item);

        return item;
    }

    private SptProfile CreateProfile()
    {
        _stashId = new MongoId();
        _sortingTableId = new MongoId();
        _equipmentId = new MongoId();
        var profileId = new MongoId();

        var profile = new SptProfile
        {
            ProfileInfo = new ProfileInfo { ProfileId = profileId, Edition = "Standard" },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new CharacterInfo { Side = "Usec" },
                    Inventory = new BotBaseInventory
                    {
                        Stash = _stashId,
                        SortingTable = _sortingTableId,
                        Equipment = _equipmentId,
                        FastPanel = [],
                        FavoriteItems = [],
                        Items =
                        [
                            new Item { Id = _stashId, Template = RealStash },
                            new Item { Id = _sortingTableId, Template = ItemTpl.SORTINGTABLE_SORTING_TABLE },
                            new Item { Id = _equipmentId, Template = RealInventory },
                        ],
                    },
                    Bonuses = [],
                    InsuredItems = [],
                    TradersInfo = [],
                    Quests = [],
                    TaskConditionCounters = [],
                    RepeatableQuests = [],
                    Customization = new Customization(),
                    Hideout = new Hideout { Production = [], Areas = [] },
                    RagfairInfo = new RagfairInfo { Offers = [] },
                },
                ScavData = new PmcData
                {
                    Info = new CharacterInfo { Side = "Savage" },
                    Inventory = new BotBaseInventory { Items = [] },
                    TradersInfo = [],
                },
            },
            UserBuildData = new UserBuilds
            {
                WeaponBuilds = [],
                EquipmentBuilds = [],
                MagazineBuilds = [],
            },
            DialogueRecords = [],
            InsuranceList = [],
            BtrDeliveryList = [],
            TraderPurchases = [],
            CustomisationUnlocks = [],
        };

        _saveServer.AddProfile(profile);
        _addedProfiles.Add(profileId);

        return profile;
    }
}
