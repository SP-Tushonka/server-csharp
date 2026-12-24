using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class StoryProgressHelperTests
{
    private static readonly MongoId LabyrinthTask = new("68e3a3d2ff05916c250a898b");
    private static readonly MongoId ScientistTape = new("688897992f6b5b76380e6af9");
    private static readonly MongoId LeshyDiary = new("68d2fd582ca1a737d107b84f");

    private StoryProgressHelper _storyProgressHelper = null!;

    [OneTimeSetUp]
    public void Initialize()
    {
        _storyProgressHelper = DI.GetInstance().GetService<StoryProgressHelper>();
    }

    [Test]
    public void RecordCompletableItems_FinishedQuest_MarksOnlyItsRequiredNotesAsRead()
    {
        var pmc = new PmcData();

        _storyProgressHelper.RecordCompletableItems(pmc, LabyrinthTask);

        MongoId[] expected = [ScientistTape];
        Assert.That(pmc.CompletableItems!.Keys, Is.EquivalentTo(expected));
        Assert.That(pmc.CompletableItems[ScientistTape], Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RecordCompletableItems_OptionalNoteAlreadyListed_KeepsItsState(bool read)
    {
        var pmc = new PmcData { CompletableItems = new Dictionary<MongoId, bool> { [LeshyDiary] = read } };

        _storyProgressHelper.RecordCompletableItems(pmc, LabyrinthTask);

        Assert.That(pmc.CompletableItems[LeshyDiary], Is.EqualTo(read));
    }
}
