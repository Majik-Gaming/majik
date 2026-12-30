using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(StormKeywordFamily.FamilyName)]
public sealed class StormKeywordProofTests
{
    private static readonly StormKeywordFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    public static TheoryData<string> Cards() => Family.Cards();

    internal static bool ReadsStorm(CardEntity row, PrintedLine line) => Family.Read(row, line) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlaysAfterTheOriginalIsCountered);

    [Theory]
    [InlineData("Astral Steel", 2)]
    [InlineData("Tempest Technique", 1)]
    public void PrintedStormHasAWholeReader(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == number);
        var reading = FamilyRegistry.LineFamilies.Select(family => family.Read(card, line))
            .OfType<LineReading>().Should().ContainSingle().Which;
        Assert.Equal(Family.Name, reading.Family);
        Assert.Equal("Storm", Family.TryRender(reading));
        Assert.Equal(new AbilityDef.Keyword("Storm"), Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        foreach (var mutant in new[]
        {
            reading with { Family = "gravestorm" }, reading with { Parameters = "2" },
            reading with { Rest = "." }, reading with { Self = card.Name },
        })
        {
            Assert.Null(Family.TryRender(mutant));
            Assert.Null(Family.Define(mutant));
        }
    }

    [Theory]
    [InlineData("Gravestorm")]
    [InlineData("Storm 1")]
    [InlineData("Storm—Pay 1 life.")]
    [InlineData("That spell gains storm.")]
    [InlineData("Storm, flying")]
    [InlineData("Storm deals 3 damage to any target.")]
    public void WholeReaderRefusesOtherLines(string text)
    {
        var card = new CardEntity { Name = "Storm", TypeLine = "Instant", OracleText = text, Layout = "normal" };
        Assert.Null(Family.Read(card, text));
    }

    [Fact]
    public void PoolPrintsStandaloneStormOnThirtyThreeCards()
    {
        var cards = FamilyCards.PoolLines()
            .SelectMany(pair => pair.Item2.Where(line => Family.Read(pair.Item1, line) is not null).Select(_ => pair.Item1.Name))
            .ToArray();
        Assert.Equal(33, cards.Length);
        Assert.Equal(33, cards.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void FactoriesDoNotInstallStorm()
    {
        Assert.Empty(Ratchet.Working.MatchingFiles("Majik.Core/CardData/Factories", @"StormHelper\s*\.\s*Build\s*\("));
    }

    [Fact]
    public void RebindingPreservesEachPrintedAndGrantedInstance()
    {
        using var game = new TestGame();
        var card = new Instant("Fixture", "{U}");
        var row = new CardEntity { Name = card.Name, TypeLine = "Instant", OracleText = "Storm\nStorm", Keywords = "[\"Storm\"]" };
        var alice = game.Alice;
        card.SetOwner(alice);
        card.SetController(alice);
        var granted = Majik.Core.Keywords.StormHelper.Build(card, alice);
        granted.IsGranted = true;
        card.AddAbility(granted);
        KeywordBinder.Bind(card, row, alice);
        KeywordBinder.Bind(card, row, alice);

        var triggers = card.Abilities.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(3, triggers.Length);
        Assert.All(triggers, trigger =>
        {
            Assert.Equal("Storm", trigger.KeywordName);
            Assert.Equal([ZoneType.Stack], trigger.ActiveZones);
        });
        Assert.Single(triggers, trigger => trigger.IsGranted);
        Assert.Equal(2, KeywordBinder.PrintedKeywords(row).Count(kw => kw is { Name: "Storm", Parameter: null }));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedStormCopiesACounteredSpellAtTwoSeats(string name) => PlayAtSeats(name, 2);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedStormCopiesACounteredSpellAtFourSeats(string name) => PlayAtSeats(name, 4);

    internal static async Task PlayAtSeats(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlaysAfterTheOriginalIsCountered(name);
    }

    private static async Task PlaysAfterTheOriginalIsCountered(string name)
    {
        using var game = Table.New();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        game.Place(alice, "Hill Giant");
        game.Place(alice, "Grizzly Bears", ZoneType.Graveyard);
        // Each of the two copies can draw a card even though the original is countered.
        for (var i = 0; i < 2; i++) game.Place(alice, "Forest", ZoneType.Library);
        game.Place(bob, "Mountain");
        game.Place(bob, "Hill Giant");
        game.Script(alice).OtherTargets = request => request.CopyRetarget is null
            ? request.LegalCandidates.Take(request.MinTargets).ToArray() : [];

        var bauble = game.Place(alice, "Mishra's Bauble", ZoneType.Hand);
        Assert.True(await game.CastAsync(alice, bauble));
        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bauble.Zone);

        var card = game.Place(alice, name, ZoneType.Hand);
        var text = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText;
        var target = CounterSpellGame.Offer(game, alice, bob, text);
        // A copy that counters the offered spell unless its controller pays asks Bob (CR 118.12); Bob declines.
        if (text!.Contains(" unless ", StringComparison.Ordinal)) game.Script(bob).QueueYesNo(false);
        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(alice, SpellLines.Mana(card.ManaCost));
        Assert.True(await game.CastAsync(alice, card));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>(), spell => spell.Card == card);
        PutTriggersOnStack(game);
        var storm = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
        Assert.Equal("Storm", storm.KeywordName);
        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(target is null ? 2 : 3, copies.Count);
        Assert.All(copies, copy =>
        {
            Assert.Equal(name, copy.Spell.Card.Name);
            Assert.Same(alice, copy.Spell.Controller);
        });
        Assert.Equal([name, "Counterspell"], casts.Select(cast => cast.Spell.Card.Name));
        Assert.Empty(game.Services.Stack.GetAll());
    }

    // Some line games isolate the spell body on a second cast. Counter each independent storm firing (CR 702.40).
    internal static async Task CounterStormForTheSpellBody(TestGame game, Card card, Majik.Core.Players.Player opponent)
    {
        if (!card.Abilities.OfType<TriggeredAbility>().Any(trigger => trigger.KeywordName == "Storm")) return;
        PutTriggersOnStack(game);
        foreach (var trigger in game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Where(trigger => trigger.KeywordName == "Storm" && ReferenceEquals(trigger.Source, card)).ToArray())
        {
            await ScenarioKit.Cast(game, opponent, "Tale's End", "1U", trigger);
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(opponent));
            Assert.DoesNotContain(trigger, game.Services.Stack.GetAll());
        }
    }

    internal static void PutTriggersOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
    }
}
