using NUnit.Framework;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Helpers;
using UnitTests.Mock;

namespace UnitTests.Tests.Helpers;

[TestFixture]
public class DatabaseImporterTests
{
    [Test]
    public void VerifyShippedFiles_ShippedData_Passes()
    {
        if (!File.Exists("./SPT_Data/checks.dat"))
        {
            Assert.Ignore("Only Release builds ship the file manifest");
        }

        var importer = new DatabaseImporter(
            new MockLogger<DatabaseImporter>(),
            DI.GetInstance().GetService<ServerLocalisationService>(),
            DI.GetInstance().GetService<ImporterUtil>()
        );

        Assert.DoesNotThrow(importer.VerifyShippedFiles);
    }
}
