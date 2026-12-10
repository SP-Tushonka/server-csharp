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
public class TraderAssortHelperTests
{
    private TraderAssortHelper _traderAssortHelper = default!;
    private TradersTable _tradersTable = default!;
    private SaveServer _saveServer = default!;

    [SetUp]
    public void Setup()
    {
        _traderAssortHelper = DI.GetInstance().GetService<TraderAssortHelper>();
        _tradersTable = DI.GetInstance().GetService<TradersTable>();
        _saveServer = DI.GetInstance().GetService<SaveServer>();
    }

    [Test]
    public void GetAssort_ChangesToResult_LeaveDatabaseAssortUntouched()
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
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Side = "Usec", Level = 1 },
                        Quests = [],
                        TradersInfo = new Dictionary<MongoId, TraderInfo>
                        {
                            {
                                Traders.PRAPOR,
                                new TraderInfo { LoyaltyLevel = 4, Unlocked = true }
                            },
                        },
                    },
                },
                SptData = new Spt(),
            }
        );
        var dbAssort = _tradersTable.GetTrader(Traders.PRAPOR).Assort;
        var dbItem = dbAssort.Items.First(item => item.Upd is not null);
        var dbStackCount = dbItem.Upd!.StackObjectsCount;

        var assort = _traderAssortHelper.GetAssort(sessionId, Traders.PRAPOR, true);
        var item = assort.Items.First(i => i.Id == dbItem.Id);
        item.Upd!.StackObjectsCount = -1;

        Assert.That(assort, Is.Not.SameAs(dbAssort));
        Assert.That(item, Is.Not.SameAs(dbItem));
        Assert.That(dbItem.Upd.StackObjectsCount, Is.EqualTo(dbStackCount));
    }

    [Test]
    public void GetAssort_LuckyScavJunkBoxForRoubles_IsSoldWithoutQuests()
    {
        var roubleBoxOffer = new MongoId("6b09ba98deec90b71400d8f7");
        var sessionId = new MongoId();
        _saveServer.AddProfile(
            new SptProfile
            {
                ProfileInfo = new SPTarkov.Server.Core.Models.Eft.Profile.Info { ProfileId = sessionId },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Info { Side = "Usec", Level = 1 },
                        Quests = [],
                        TradersInfo = new Dictionary<MongoId, TraderInfo>
                        {
                            {
                                Traders.THERAPIST,
                                new TraderInfo { LoyaltyLevel = 1, Unlocked = true }
                            },
                        },
                    },
                },
                SptData = new Spt(),
            }
        );

        var assort = _traderAssortHelper.GetAssort(sessionId, Traders.THERAPIST);

        Assert.That(assort.Items.Select(item => item.Id), Does.Contain(roubleBoxOffer));
    }
}
