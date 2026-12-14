using NUnit.Framework;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Json;
using UnitTests.Mock;

namespace UnitTests.Tests.Services;

[TestFixture]
public class LocalisationServiceTests
{
    [Test]
    public void GetText_SimultaneousFirstCallsLoadLocalesOnce()
    {
        var service = new SlowLocalisationService(DI.GetInstance().GetService<LocaleService>());
        using var start = new Barrier(8);
        var texts = new string[8];
        var threads = new Thread[8];

        for (var index = 0; index < threads.Length; index++)
        {
            var slot = index;
            threads[slot] = new Thread(() =>
            {
                start.SignalAndWait();
                texts[slot] = service.GetText("greeting");
            });
            threads[slot].Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        Assert.That(service.LoadCount, Is.EqualTo(1));
        Assert.That(texts, Is.All.EqualTo("hello"));
    }

    private sealed class SlowLocalisationService(LocaleService localeService)
        : AbstractLocalisationService<SlowLocalisationService>(new MockLogger<SlowLocalisationService>(), localeService)
    {
        private int _loadCount;

        public int LoadCount
        {
            get { return _loadCount; }
        }

        protected override void LoadLocales()
        {
            Interlocked.Increment(ref _loadCount);
            Thread.Sleep(100);
            LoadedLocales["en"] = new LazyLoad<Dictionary<string, string>>(() => new() { ["greeting"] = "hello" }, cacheValue: true);
            LocalesHydrated = true;
        }
    }
}
