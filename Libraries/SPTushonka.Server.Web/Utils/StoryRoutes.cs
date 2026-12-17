using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Web.Models.Profiles;

namespace SPTarkov.Server.Web.Utils;

/// <summary>
///     The ways to play each story chapter
/// </summary>
public static class StoryRoutes
{
    private static readonly MongoId _fallingSkies = new("68cbcdc4c964ab83cc0c928e");
    private static readonly MongoId _blueFire = new("68e784b7fa3f1fa3770094ba");
    private static readonly MongoId _boreas = new("69d38381cea4b428690ea1d9");

    private static readonly MongoId _ticket = new("68da33fe00868edcb6025ac4");

    private static readonly MongoId _handOverCase = new("679cdee4ce3a208fee0ad657");
    private static readonly MongoId _keepCase = new("68cd7d6d9510d63fdb05a76a");
    private static readonly MongoId _handOverFragment = new("67b892b832f50fb7ec084426");
    private static readonly MongoId _keepFragment = new("67b892ba0e9aad30720bfc56");

    private static readonly MongoId _kermanOffer = new("67bc8c817801bf5c41017b73");
    private static readonly MongoId _encryptionDevice = new("67bc9d70adb794ecb40f5755");
    private static readonly MongoId _kermanAgreement = new("68e7e20801bd936405037bee");
    private static readonly MongoId _evidence = new("67bdeeee884b40ea9d08b5c4");
    private static readonly MongoId _negotiation = new("68f16d504a7305f74f0c746b");
    private static readonly MongoId _leftKerman = new("68e8dce208620f0442ba80cb");

    private static readonly IReadOnlyList<MongoId> _ticketHelpers =
    [
        new("690b65b50bb26b80c40db801"),
        new("68f170a1f8b4707778060f50"),
        new("690bcbc40fedd79ea70d643e"),
    ];

    private static readonly IReadOnlyList<MongoId> _blueFireNotes = [new("67b892b338076c36e50abfb5")];

    private static readonly IReadOnlyList<StoryTalk> _blueFireTalks =
    [
        new(new("67b892b4884d39aaea04ef26"), QuestStatusEnum.Success, new("6a04f439a20c93e80120d5c9"), 2),
    ];

    public static readonly IReadOnlyList<StoryRoute> All =
    [
        new("tour", new("68cbd33676fe74b1e80bfd91")) { Fails = [new("69029e0aede95b6cf90c04f7")] },
        new("falling-skies-keep", _fallingSkies, "profiles-story-route-keep-case")
        {
            Helpers = [new("6914f60df06f0ee753006191")],
            Taken = [_keepCase],
            NotTaken = [_handOverCase],
        },
        new("falling-skies-hand-over", _fallingSkies, "profiles-story-route-hand-over-case")
        {
            Helpers = [new("6914f60df06f0ee753006191")],
            Taken = [_handOverCase],
            NotTaken = [_keepCase],
        },
        new("labyrinth", new("68e3a35002661eb2d30ce387"))
        {
            Helpers = [new("68e3a3abf1bccd83c50a5887")],
            Notes = [new("68e3a3e51edf1ca810009a99")],
        },
        new("batya", new("68da36cf7cff54fc6109874a")) { Helpers = [new("68d68948fa5f24b696041a6d"), new("68d96e13ad43b0dd520c6cb8")] },
        new("blue-fire-hand-over", _blueFire, "profiles-story-route-hand-over-fragment")
        {
            Notes = _blueFireNotes,
            Talks = _blueFireTalks,
            Taken = [_handOverFragment],
            NotTaken = [_keepFragment],
        },
        new("blue-fire-keep", _blueFire, "profiles-story-route-keep-fragment")
        {
            Notes = _blueFireNotes,
            Talks = _blueFireTalks,
            Taken = [_keepFragment],
            NotTaken = [_handOverFragment],
        },
        new("they-are-already-here", new("6903d779fdfc4078740a4bd0"))
        {
            Helpers = [new("68e79a6301bd936405037b5a")],
            Notes = [new("68588ec88b0cb7b6f80f9339")],
            Talks = [new(new("68588edc157cc3165608f2b7"), QuestStatusEnum.Success, new("68ebbae7ddc4efdeedfdd875"), 1)],
        },
        new("accidental-witness", new("69052e18e680c2d3e3034d3a")) { Helpers = [new("68f0f549e3f6be22030204a9")] },
        new("the-unheard", new("6900927ab7d28358f80b9421")) { Notes = [new("67ced00eceefc356a10fd405")] },
        Boreas("boreas-reserve", "profiles-story-route-boreas-reserve", 1),
        Boreas("boreas-filters", "profiles-story-route-boreas-filters", 2),
        Boreas("boreas-fluid", "profiles-story-route-boreas-fluid", 3),
        new("ticket-humanity", _ticket, "profiles-story-route-ticket-humanity")
        {
            Helpers = _ticketHelpers,
            Taken = [_kermanOffer, _kermanAgreement, _evidence, new("67bdf2cecf0cc29475092199"), new("68e9156369a053d132045c56")],
            Fails = [_encryptionDevice],
            Finisher = new("67bdf8c066ca1d79a202463a"),
            MailedItem = ItemTpl.KEYCARD_REPROGRAMMED_RFID_KEYCARD_WITH_MR_KERMANS_HASH_CODES,
        },
        new("ticket-yourself", _ticket, "profiles-story-route-ticket-yourself")
        {
            Helpers = _ticketHelpers,
            Taken = [_kermanOffer, _kermanAgreement],
            NotTaken = [_evidence, _negotiation],
            Fails = [_encryptionDevice, _evidence, _negotiation],
            Talks = [new(_negotiation, QuestStatusEnum.Fail, _leftKerman, 1)],
            Finisher = new("67c9877aff0329206209cb67"),
        },
        new("ticket-survived", _ticket, "profiles-story-route-ticket-survived")
        {
            Helpers = _ticketHelpers,
            NotTaken = [_kermanOffer],
            Fails = [_kermanOffer],
            Talks = [new(_kermanOffer, QuestStatusEnum.Fail, _leftKerman, 1)],
            Finisher = new("67c08f0268e50a07b10d25a6"),
        },
        new("ticket-darkness", _ticket, "profiles-story-route-ticket-darkness")
        {
            Helpers = _ticketHelpers,
            Taken = [_handOverCase, _kermanOffer],
            NotTaken = [_kermanAgreement],
            Fails = [_encryptionDevice, _kermanAgreement],
            Talks = [new(_kermanAgreement, QuestStatusEnum.Fail, _leftKerman, 1)],
            Finisher = new("67c862bd9f9b7ef9090651d8"),
        },
    ];

    /// <summary>
    ///     Get the ways to play a chapter
    /// </summary>
    /// <param name="chapterId">Chapter to look up</param>
    /// <returns>Its routes, empty when it can only be played task by task</returns>
    public static List<StoryRoute> For(MongoId chapterId)
    {
        List<StoryRoute> routes = [];
        foreach (var route in All)
        {
            if (route.ChapterId == chapterId)
            {
                routes.Add(route);
            }
        }

        return routes;
    }

    private static StoryRoute Boreas(string id, string labelKey, int transport)
    {
        MongoId findTransport = new("69aafbfa47e01d12cc087d0f");

        return new StoryRoute(id, _boreas, labelKey)
        {
            Helpers =
            [
                new("69a044d82c3521e14b023507"),
                new("69ba68f4a50582c0b80e7659"),
                new("69b04f2f4ec955a5f40828a3"),
                new("69fa1243426d4dd265031b36"),
                new("69f1cd1c7a6f9bce6d093bda"),
                new("69f9d3a1380722e86208fce4"),
            ],
            Talks =
            [
                new(findTransport, QuestStatusEnum.Started, new("69b297fd9fd8730942edc1f7"), transport, IsChoice: true),
                new(findTransport, QuestStatusEnum.Started, new("69ba66693bc50a7ca0fb1809"), 1),
                new(new("69baba34790f8452d305ae08"), QuestStatusEnum.Success, new("69bbb8deed658cb297b6e78c"), 3),
            ],
        };
    }
}
