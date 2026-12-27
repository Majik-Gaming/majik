using System.Diagnostics;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SacrificeReturnFromGraveyardInAGameTests(ITestOutputHelper output)
{
    private const string Promise = "The Promise of Kahless";
    private const string Changeling = "Woodland Changeling";

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task OnlyAcceptanceReturnsTheOtherMatchingCards(int seats, bool accept)
    {
        using var game = New(seats);
        var fodder = Warrior(game, game.Alice, ZoneType.Battlefield);
        var twin = Warrior(game, game.Alice, ZoneType.Graveyard);
        var klingon = Creature(game, game.Alice, "Klingon", ZoneType.Graveyard, CardSubtype.Klingon);
        var changeling = game.Place(game.Alice, Changeling, ZoneType.Graveyard);
        var kindred = Kindred(game, ZoneType.Graveyard);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var opposing = Warrior(game, game.Bob, ZoneType.Graveyard);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var spell = await CastPromise(game);
        Assert.Empty(Offers(log));
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);

        var atEntry = new List<(ZoneType Spell, ZoneType Twin, ZoneType Klingon, ZoneType Changeling)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e is { FromZone: ZoneType.Graveyard, ToZone: ZoneType.Battlefield })
                atEntry.Add((spell.Zone, twin.Zone, klingon.Zone, changeling.Zone));
        });
        game.Script(game.Alice).QueueYesNo(accept);
        await game.ResolveAsync();

        Assert.Single(Offers(log));
        Assert.Equal(accept ? ZoneType.Graveyard : ZoneType.Battlefield, fodder.Zone);
        Assert.Equal(accept ? 3 : 0, atEntry.Count);
        Assert.All(atEntry, entry => Assert.Equal(
            (ZoneType.Stack, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Battlefield), entry));
        Assert.All(new[] { twin, klingon, changeling }, c =>
        {
            Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Graveyard, c.Zone);
            Assert.Same(game.Alice, c.Controller);
        });
        Assert.All(new[] { kindred, bear, opposing }, c => Assert.Equal(ZoneType.Graveyard, c.Zone));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CounteredOrWithoutFodderMakesNoOffer(int seats, bool countered)
    {
        using var game = New(seats);
        var fodder = Warrior(game, countered ? game.Alice : game.Bob, ZoneType.Battlefield);
        game.Place(game.Alice, "Grizzly Bears");
        var returned = Warrior(game, game.Alice, ZoneType.Graveyard);
        var log = new DecisionLog();
        log.Attach(game.Game);
        await CastPromise(game);
        if (countered) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Empty(Offers(log));
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        Assert.Equal(ZoneType.Graveyard, returned.Zone);
    }

    [Theory]
    [InlineData(2, "kindred")]
    [InlineData(2, "token")]
    [InlineData(2, "stolen")]
    [InlineData(4, "kindred")]
    [InlineData(4, "token")]
    [InlineData(4, "stolen")]
    public async Task AnyControlledMatchingPermanentPays(int seats, string form)
    {
        using var game = New(seats);
        var twin = Warrior(game, game.Alice, ZoneType.Graveyard);
        var donor = Warrior(game, game.Bob, ZoneType.Battlefield);
        var fodder = form switch
        {
            "kindred" => (Permanent)Kindred(game, ZoneType.Battlefield),
            "token" => Assert.Single(TokenFactory.CreateCopies(donor, game.Alice, 1, game.Services.Zones)),
            _ => donor,
        };
        if (form == "stolen")
        {
            using var scope = game.Game.EnterScope();
            donor.ChangeController(game.Alice);
        }

        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        await CastPromise(game);
        await game.ResolveAsync();

        Assert.Same(fodder, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(ZoneType.Battlefield, twin.Zone);
        if (form == "stolen") Assert.Contains(donor, game.Bob.Zones.Graveyard.CardsView);
        if (form == "kindred") Assert.Contains(fodder, game.Alice.Zones.Graveyard.CardsView);
        if (form == "token") Assert.DoesNotContain(fodder, game.Alice.Zones.Graveyard.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task RedirectingThePaymentDoesNotExcludeAnyOtherCard(int seats) => RedirectedPayment(seats);

    internal static async Task RedirectedPayment(int seats)
    {
        using var game = New(seats);
        var fodder = Warrior(game, game.Alice, ZoneType.Battlefield);
        var twin = Warrior(game, game.Alice, ZoneType.Graveyard);
        var forbidden = Warrior(game, game.Alice, ZoneType.Graveyard);
        var exile = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == fodder && move.ToZone == ZoneType.Graveyard,
            (move, _) => { exile++; return move with { ToZone = ZoneType.Exile }; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == forbidden && move.ToZone == ZoneType.Battlefield,
            (_, _) => null, prohibition: true));
        game.Script(game.Alice).QueueYesNo(true);
        await CastPromise(game);
        await game.ResolveAsync();
        Assert.Equal(1, exile);
        Assert.Equal(ZoneType.Exile, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, twin.Zone);
        Assert.Equal(ZoneType.Graveyard, forbidden.Zone);
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(4, 10)]
    [InlineData(4, 100)]
    public async Task AFullGraveyardReturnsOneBatch(int seats, int count)
    {
        using var game = New(seats);
        Warrior(game, game.Alice, ZoneType.Battlefield);
        for (var i = 0; i < count; i++)
            if (i % 2 == 0) Warrior(game, game.Alice, ZoneType.Graveyard);
            else game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        await CastPromise(game);

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var resolution = TimeSpan.Zero;
        var allocated = GC.GetTotalAllocatedBytes();
        await Benchmark.OnceAsync(TimeSpan.MaxValue, game.ResolveAsync, elapsed => resolution = elapsed);
        output.WriteLine($"Resolving with {count} graveyard cards took {resolution.TotalMilliseconds:F1} ms"
            + $", used {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms of CPU"
            + $", and allocated {GC.GetTotalAllocatedBytes() - allocated:N0} bytes across the test process.");

        var entries = moves.Where(e => e is { FromZone: ZoneType.Graveyard, ToZone: ZoneType.Battlefield }).ToArray();
        Assert.Equal(count / 2, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(e => e.Simultaneous).Distinct()));
        Assert.Equal(count / 2, entries.Select(e => e.Card.InstanceId).Distinct().Count());
    }

    private static async Task<Card> CastPromise(TestGame game)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, Promise, ZoneType.Hand);
        game.AddMana(game.Alice, "4B");
        Assert.True(await game.CastAsync(game.Alice, spell));
        return spell;
    }

    private static IEnumerable<YesNo> Offers(DecisionLog log) =>
        log.Entries.Select(entry => entry.Decision).OfType<YesNo>().Where(question => question.Offer is not null);

    private static Permanent Warrior(TestGame game, Player player, ZoneType zone, int size = 2) =>
        SacrificeReturnFromGraveyardSpellGame.Warrior(game, player, zone, size);

    private static Permanent Creature(TestGame game, Player player, string name, ZoneType zone, params CardSubtype[] subtypes) =>
        (Permanent)game.Place(player, DefinitionBuild.Build(CardDefinition.Creature(name, "{3}{B}", 4, 4)
            .WithSubtypes(subtypes).Build(), player), zone);

    private static Card Kindred(TestGame game, ZoneType zone) =>
        (Card)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Kindred", "{1}{B}")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Warrior).Build(), game.Alice), zone);

    private static TestGame New(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }
}
