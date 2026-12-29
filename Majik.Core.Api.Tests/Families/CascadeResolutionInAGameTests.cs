using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Tests the free-cast offer by mana value, legal targets, and the chosen spell face.")]
public sealed class CascadeResolutionInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachInstanceResolvesSeparatelyAfterTheOriginalIsCountered(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var first = game.Place(alice, "Hill Giant", ZoneType.Library);
        var second = game.Place(alice, "Grizzly Bears", ZoneType.Library);
        var fixture = CardDefinition.Sorcery("Double Cascade", "{4}{G}")
            .WithKeyword("Cascade").WithKeyword("Cascade")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build();
        var card = game.Place(alice, DefinitionBuild.Build(fixture, alice), ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(alice, "4G");

        Assert.True(await game.CastAsync(alice, card));
        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == "Cascade"));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(20, alice.LifeTotal);
        Assert.Equal(new[] { first, second }, casts.Skip(2).Select(entry => entry.Spell.Card));
        Assert.All(new[] { first, second }, hit => Assert.Equal(ZoneType.Battlefield, hit.Zone));
    }

    [Theory]
    [InlineData("Murder", false, false)]
    [InlineData("Lightning Bolt", true, true)]
    [InlineData("Grizzly Bears", false, true)]
    public async Task UncastableCancelledAndDeclinedHitsGoToTheBottom(string hitName, bool cancel, bool offered)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var miss = game.Place(alice, "Forest", ZoneType.Library);
        var hit = game.Place(alice, hitName, ZoneType.Library);
        var next = game.Place(alice, "Mountain", ZoneType.Library);
        var script = game.Script(alice);
        if (offered) script.QueueYesNo(cancel);
        if (cancel) script.OtherTargets = _ => throw new CastCancelledException();
        var casts = game.Record<SpellCastEvent>();

        await CastCascade(game, "{4}{G}", "4G");
        await game.ResolveAsync();

        Assert.Single(casts);
        Assert.Equal(cancel ? 1 : 0, script.TargetRequestsSeen.Count);
        if (!offered) Assert.NotEmpty(script.UnavailableCasts);
        Assert.Same(next, alice.Zones.Library.CardsView[0]);
        Assert.All(new[] { miss, hit }, card => Assert.Equal(ZoneType.Library, card.Zone));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(734)]
    public async Task AnExhaustedLibraryReturnsEveryExileInASecretOrder(int seed)
    {
        using var game = new TestGame(seed: seed);
        var alice = game.Alice;
        var cards = new[] { "Forest", "Island", "Mountain", "Plains", "Swamp", "Hill Giant" }
            .Select(name => game.Place(alice, name, ZoneType.Library)).ToArray();
        var moves = game.Record<CardMovedEvent>();
        game.Script(alice).OtherOptionalAnswer = () => throw new InvalidOperationException("There is no eligible card.");

        await CastCascade(game, "{3}{G}", "3G"); // Hill Giant has equal mana value.
        await game.ResolveAsync();

        Assert.False(alice.HasLost);
        Assert.Equal(cards, moves.Where(move => move is { FromZone: ZoneType.Exile, ToZone: ZoneType.Library })
            .Select(move => move.ArrivedCard));
        Assert.Equal(cards.OrderBy(card => card.Name), alice.Zones.Library.CardsView.OrderBy(card => card.Name));
        Assert.False(cards.SequenceEqual(alice.Zones.Library.CardsView));
    }

    [Fact]
    public async Task TheAnnouncedXStaysInTheBoundAfterTheSpellIsCountered()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var hit = game.Place(alice, "Grizzly Bears", ZoneType.Library);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueX(2);
        await CastCascade(game, "{X}{G}", "2G");
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        StormKeywordProofTests.PutTriggersOnStack(game);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, hit.Zone);
    }

    [Theory]
    [InlineData("Fire // Ice", "Fire // Ice", 5, 2)]
    [InlineData("Birgi, God of Storytelling", "Birgi, God of Storytelling", 4, 3)]
    [InlineData("Fae of Wishes", "Fae of Wishes", 3, 2)]
    [InlineData("Crashing Footfalls", "Crashing Footfalls", 1, 0)]
    public async Task OnlyAnEligibleResultingSpellCanBeCast(string cardName, string spellName, int bound, int value)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, cardName, ZoneType.Library);
        game.Place(game.Bob, "Grizzly Bears");
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        if (cardName == "Fire // Ice") game.Script(alice).QueueMode(0);
        var casts = game.Record<SpellCastEvent>();

        await CastCascade(game, $"{{{bound}}}", bound.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await game.ResolveAsync();

        Assert.Equal(2, casts.Count);
        Assert.Equal(spellName, casts[1].Spell.Card.Name);
        Assert.Equal(value, casts[1].AnnouncedManaValue);
    }

    [Fact]
    public async Task ACombinedSplitCardAtTheBoundIsPassed()
    {
        using var game = new TestGame();
        var split = game.Place(game.Alice, "Fire // Ice", ZoneType.Library);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(true);

        await CastCascade(game, "{4}", "4");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Library, split.Zone);
    }

    [Fact]
    public async Task AFreeCastStillOffersKicker()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var target = game.Place(game.Bob, "Hill Giant");
        game.Place(alice, "Tear Asunder", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueMode(0);
        game.Script(alice).QueueTargets([target]);

        await CastCascade(game, "{3}", "3");
        game.AddMana(alice, "1B");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.True(Assert.IsType<Majik.Core.Spells.Spell>(casts[^1].Spell).WasKicked);
    }

    [Fact]
    public async Task ARestrictionPreventsTheCastAndLeavesTheHitInTheLibrary()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Drannith Magistrate");
        var hit = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();

        await CastCascade(game, "{3}", "3");
        await game.ResolveAsync();

        Assert.Single(casts);
        Assert.Equal(ZoneType.Library, hit.Zone);
        Assert.NotEmpty(game.Script(game.Alice).UnavailableCasts);
    }

    private static async Task CastCascade(TestGame game, string cost, string mana)
    {
        var fixture = CardDefinition.Sorcery("Cascade Fixture", cost).WithKeyword("Cascade")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build();
        var alice = game.Alice;
        var source = game.Place(alice, DefinitionBuild.Build(fixture, alice), ZoneType.Hand);
        game.AddMana(alice, mana);
        Assert.True(await game.CastAsync(alice, source));
    }
}
