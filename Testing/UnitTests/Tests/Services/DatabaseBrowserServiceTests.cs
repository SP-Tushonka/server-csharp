using NUnit.Framework;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Services.DatabaseBrowser;

namespace UnitTests.Tests.Services;

[TestFixture]
public class DatabaseBrowserServiceTests
{
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string SupplementsQuestId = "5b478ff486f7744d184ecbbf";
    private const string SupplementsHandoverItemId = "59e7715586f7742ee5789605";

    private DatabaseBrowserService _service = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        var di = DI.GetInstance();
        _service = new DatabaseBrowserService(
            di.GetService<TemplateTable>(),
            di.GetService<BotTable>(),
            di.GetService<GlobalTable>(),
            di.GetService<TradersTable>(),
            di.GetService<HideoutTable>(),
            di.GetService<LocationTable>(),
            di.GetService<LocaleTable>(),
            di.GetService<LocaleService>(),
            di.GetService<ServerLocalisationService>(),
            di.GetService<JsonUtil>()
        );
    }

    [Test]
    public void EveryTableBuilds()
    {
        foreach (var table in _service.Tables)
        {
            var definition = _service.GetTable(table.Id);

            Assert.That(definition.Id, Is.EqualTo(table.Id));
            if (table.Id != DatabaseBrowserService.CustomAchievementsTableId)
            {
                Assert.That(definition.Rows, Is.Not.Empty, table.Name);
            }
        }
    }

    [Test]
    public void EveryLinkPointsAtARowThatExists()
    {
        var rowIds = _service.Tables.ToDictionary(
            table => table.Id,
            table => _service.GetTable(table.Id).Rows.Select(row => row.Id).ToHashSet()
        );

        foreach (var table in _service.Tables.Where(table => table.Id != DatabaseBrowserService.LocalesTableId))
        {
            foreach (var row in _service.GetTable(table.Id).Rows)
            {
                var links = row
                    .DetailSections.SelectMany(section => section.Values)
                    .Select(value => value.Link)
                    .Concat(_service.GetRelations(row.Id).Select(relation => relation.Link));

                foreach (var link in links.Where(link => link is not null))
                {
                    Assert.That(
                        rowIds[link!.TableId],
                        Does.Contain(link.RowId),
                        $"{table.Name} {row.Id} links to {link.TableId} {link.RowId}"
                    );
                }
            }
        }
    }

    [Test]
    public void ResolvesTraderIdToItsLocaleName()
    {
        var link = _service.Resolve(TherapistId);

        Assert.That(link, Is.Not.Null);
        Assert.That(link!.TableId, Is.EqualTo(DatabaseBrowserService.TradersTableId));
        Assert.That(link.Title, Is.EqualTo("Therapist"));
    }

    [Test]
    public void QuestObjectivesReadAsText()
    {
        var quest = _service.GetTable(DatabaseBrowserService.QuestsTableId).Rows.Single(row => row.Id == SupplementsQuestId);
        var objectives = quest.DetailSections.Single(section => section.Title == "Objectives");

        Assert.That(quest.Title, Is.EqualTo("Supplements"));
        Assert.That(objectives.IsList, Is.True);
        Assert.That(objectives.Values, Has.Count.EqualTo(6));
        Assert.That(objectives.Values[0].Link?.RowId, Is.EqualTo(SupplementsHandoverItemId));
        Assert.That(objectives.Values[0].Value, Does.StartWith("Hand over"));
        Assert.That(quest.Description, Is.Not.EqualTo("No description available."));
    }

    [Test]
    public void ItemListsTheQuestThatAsksForIt()
    {
        var relations = _service.GetRelations(SupplementsHandoverItemId);

        Assert.That(relations.Any(relation => relation.Group == "Quest objectives" && relation.Link.RowId == SupplementsQuestId), Is.True);
    }

    [Test]
    public void RefreshRebuildsTables()
    {
        var before = _service.GetTable(DatabaseBrowserService.TradersTableId);

        _service.Refresh();

        Assert.That(_service.GetTable(DatabaseBrowserService.TradersTableId), Is.Not.SameAs(before));
    }
}
