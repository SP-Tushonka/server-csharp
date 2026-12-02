using NUnit.Framework;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Helpers.Bot;

namespace UnitTests.Tests.Generators;

[TestFixture]
public class BotTemplateCloneTests
{
    private BotGenerator _generator = default!;
    private BotHelper _botHelper = default!;

    [SetUp]
    public void Setup()
    {
        _generator = DI.GetInstance().GetService<BotGenerator>();
        _botHelper = DI.GetInstance().GetService<BotHelper>();
    }

    [Test]
    public void CloneBotTemplate_ChangeablePartsAreCopies_ReadOnlyPartsAreShared()
    {
        var template = _botHelper.GetBotTemplate("usec")!;

        var clone = _generator.CloneBotTemplate(template)!;

        Assert.That(clone, Is.Not.SameAs(template));
        Assert.That(clone.BotAppearance, Is.Not.SameAs(template.BotAppearance));
        Assert.That(clone.BotChances, Is.Not.SameAs(template.BotChances));
        Assert.That(clone.BotGeneration, Is.Not.SameAs(template.BotGeneration));
        Assert.That(clone.BotInventory, Is.Not.SameAs(template.BotInventory));
        Assert.That(clone.BotInventory.Equipment, Is.Not.SameAs(template.BotInventory.Equipment));
        Assert.That(clone.BotInventory.Items, Is.Not.SameAs(template.BotInventory.Items));
        Assert.That(clone.BotInventory.Mods, Is.Not.SameAs(template.BotInventory.Mods));
        Assert.That(clone.BotDifficulty, Is.SameAs(template.BotDifficulty));
        Assert.That(clone.BotExperience, Is.SameAs(template.BotExperience));
        Assert.That(clone.FirstNames, Is.SameAs(template.FirstNames));
        Assert.That(clone.LastNames, Is.SameAs(template.LastNames));
        Assert.That(clone.BotHealth, Is.SameAs(template.BotHealth));
        Assert.That(clone.BotSkills, Is.SameAs(template.BotSkills));
    }

    [Test]
    public void CloneBotTemplate_NoTemplate_ReturnsNull()
    {
        Assert.That(_generator.CloneBotTemplate(null), Is.Null);
    }
}
