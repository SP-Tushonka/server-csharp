using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace UnitTests.Tests.Extensions;

[TestFixture]
public class QuestConditionExtensionsTests
{
    [TestCase(null, null, false)]
    [TestCase("", null, false)]
    [TestCase("", false, false)]
    [TestCase("694a79ac3b98590cfb8423b0", null, true)]
    [TestCase("694a79ac3b98590cfb8423b0", false, true)]
    [TestCase("694a79ac3b98590cfb8423b0", true, false)]
    public void IsOptional_OnlyUnnecessaryObjectivesUnderAnother(string? parentId, bool? isNecessary, bool expected)
    {
        var condition = new QuestCondition
        {
            Id = new MongoId(),
            DynamicLocale = false,
            ConditionType = "CompletableItem",
            ParentId = parentId,
            IsNecessary = isNecessary,
        };

        Assert.That(condition.IsOptional(), Is.EqualTo(expected));
    }
}
