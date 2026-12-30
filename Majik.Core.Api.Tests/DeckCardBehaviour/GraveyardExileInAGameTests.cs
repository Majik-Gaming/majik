using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The class "if a [kind of] card (or token) would be put into a[n owner's]
/// graveyard from anywhere, exile it instead" (CR 614.1a, 614.6), in real
/// games with deck-built cards: Rest in Peace, Leyline of the Void, Dryad
/// Militant. A replacement applies while its source is on the battlefield; a
/// creature exiled instead never dies, so "when this dies" abilities (undying,
/// CR 702.93) do not trigger.
/// </summary>
public sealed class GraveyardExileInAGameTests
{
    /// <summary>Alice casts Lightning Bolt at Bob's Grizzly Bears with
    /// <paramref name="alicesPermanent"/> on her battlefield.</summary>
    private static async Task<LiveTable> BoltTheBears(string alicesPermanent, string bobsCreature = "Grizzly Bears")
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: [alicesPermanent, "Mountain"]),
            new Seat(Battlefield: [bobsCreature]));
        t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, bobsCreature).InstanceId);
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        await t.RunAsync(t.InMain(() => LiveTable.Cast(bolt)));
        t.Problems.Should().BeEmpty();
        return t;
    }

    private static int Count(Majik.Core.Players.Player p, ZoneType zone, string name) =>
        p.Zones.GetZone(zone).GetCards().Count(c => c.Name == name);

    [Fact]
    public async Task RestInPeace_ADestroyedCreatureAndTheResolvedSpell_AreExiled_NotPutIntoAGraveyard()
    {
        var t = await BoltTheBears("Rest in Peace");

        Count(t.Bob, ZoneType.Exile, "Grizzly Bears").Should().Be(1, "the Bears would go to Bob's graveyard: exiled instead");
        Count(t.Alice, ZoneType.Exile, "Lightning Bolt").Should().Be(1, "a resolved spell would go to its owner's graveyard: exiled instead");
        t.Alice.Zones.Graveyard.Count.Should().Be(0);
        t.Bob.Zones.Graveyard.Count.Should().Be(0);
    }

    [Fact]
    public async Task RestInPeace_AnUndyingCreature_IsExiled_AndDoesNotReturn()
    {
        var t = await BoltTheBears("Rest in Peace", bobsCreature: "Young Wolf");

        Count(t.Bob, ZoneType.Exile, "Young Wolf").Should().Be(1);
        Count(t.Bob, ZoneType.Battlefield, "Young Wolf").Should().Be(0, "it never died, so undying did not trigger (CR 702.93a)");
    }

    [Fact]
    [Validates("Rest in Peace", 1)]
    public async Task RestInPeace_WhenItEnters_EveryGraveyardIsExiled()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Rest in Peace"], Battlefield: ["Plains", "Mountain"], Graveyard: ["Lightning Bolt"]),
            new Seat(Graveyard: ["Grizzly Bears", "Young Wolf"]));
        var rip = t.In(t.Alice, ZoneType.Hand, "Rest in Peace");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(rip)));

        t.Problems.Should().BeEmpty();
        rip.Zone.Should().Be(ZoneType.Battlefield, "{1}{W}: a Plains for {W} and a Mountain for {1}");
        rip.Should().BeAssignableTo<Enchantment>();
        t.Alice.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(l => l.IsTapped);
        t.Alice.Zones.Graveyard.Count.Should().Be(0);
        t.Bob.Zones.Graveyard.Count.Should().Be(0);
        Count(t.Alice, ZoneType.Exile, "Lightning Bolt").Should().Be(1);
        (Count(t.Bob, ZoneType.Exile, "Grizzly Bears") + Count(t.Bob, ZoneType.Exile, "Young Wolf")).Should().Be(2);
    }

    [Fact]
    public async Task RestInPeace_TwoMountains_CannotPayItsWhite()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Rest in Peace"], Battlefield: ["Mountain", "Mountain"]),
            new Seat());
        var rip = t.In(t.Alice, ZoneType.Hand, "Rest in Peace");
        var offered = false;

        await t.RunAsync(p =>
        {
            if (t.AliceTurn && p.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == rip.InstanceId) == true) offered = true;
            return null;
        });

        t.Problems.Should().BeEmpty();
        offered.Should().BeFalse("its cost has {W}");
        rip.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>Ruling 2012-10-01: Rest in Peace sees itself leave. Destroyed,
    /// it is exiled; the spell that destroyed it resolves after it is gone and
    /// goes to the graveyard.</summary>
    [Fact]
    public async Task RestInPeace_DestroyedByTear_IsExiled_AndTearGoesToTheGraveyard()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Wear // Tear"], Battlefield: ["Plains"]),
            new Seat(Battlefield: ["Rest in Peace"]));
        var card = t.In(t.Alice, ZoneType.Hand, "Wear // Tear");
        var rip = t.In(t.Bob, ZoneType.Battlefield, "Rest in Peace");
        t.PreferTargets.Add(rip.InstanceId);
        var sent = false;

        await t.RunAsync(p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            var o = p.LegalActions?.CastOptions?.FirstOrDefault(x => x.CardInstanceId == card.InstanceId && x.Label == "Cast Tear");
            if (o is null) return null;
            sent = true;
            return new Majik.Core.Api.Commands.CastSpellCommand(card.InstanceId, Array.Empty<Guid>(), null, null, o.Id);
        });

        t.Problems.Should().BeEmpty();
        sent.Should().BeTrue();
        rip.Zone.Should().Be(ZoneType.Exile, "Rest in Peace's own move to the graveyard is replaced (ruling 2012-10-01)");
        card.Zone.Should().Be(ZoneType.Graveyard, "Tear resolves after Rest in Peace has left");
    }

    /// <summary>A destroy spell's move now goes through the zone service and is
    /// announced: a "when this dies" trigger fires, exactly once.</summary>
    [Fact]
    public async Task Murder_OnDoomedTraveler_ItsDiesTriggerFiresExactlyOnce()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Murder"], Battlefield: ["Swamp", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Doomed Traveler"]));
        var murder = t.In(t.Alice, ZoneType.Hand, "Murder");
        var traveler = t.In(t.Bob, ZoneType.Battlefield, "Doomed Traveler");
        t.PreferTargets.Add(traveler.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(murder)));

        t.Problems.Should().BeEmpty();
        traveler.Zone.Should().Be(ZoneType.Graveyard);
        t.Bob.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true }).Should().Be(1,
            "Doomed Traveler died once: one Spirit token");
    }

    [Fact]
    public async Task RestInPeace_InTheLibrary_ReplacesNothing()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"], Library: ["Rest in Peace"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(bolt)));

        t.Problems.Should().BeEmpty();
        Count(t.Bob, ZoneType.Graveyard, "Grizzly Bears").Should().Be(1, "Rest in Peace applies only on the battlefield (CR 614.12)");
        Count(t.Alice, ZoneType.Graveyard, "Lightning Bolt").Should().Be(1);
    }

    [Fact]
    public async Task LeylineOfTheVoid_ExilesOnlyWhatWouldGoToAnOpponentsGraveyard()
    {
        var t = await BoltTheBears("Leyline of the Void");

        Count(t.Bob, ZoneType.Exile, "Grizzly Bears").Should().Be(1, "Bob is Alice's opponent");
        Count(t.Alice, ZoneType.Graveyard, "Lightning Bolt").Should().Be(1, "Alice's own graveyard is not affected");
    }

    [Fact]
    public async Task DryadMilitant_ExilesOnlyInstantAndSorceryCards()
    {
        var t = await BoltTheBears("Dryad Militant");

        Count(t.Alice, ZoneType.Exile, "Lightning Bolt").Should().Be(1, "an instant card would go to a graveyard");
        Count(t.Bob, ZoneType.Graveyard, "Grizzly Bears").Should().Be(1, "a creature card is not affected");
    }

    [Fact]
    public async Task Necrodominance_ExilesOnlyWhatWouldGoToItsControllersGraveyard()
    {
        var t = await BoltTheBears("Necrodominance");

        Count(t.Alice, ZoneType.Exile, "Lightning Bolt").Should().Be(1, "Alice's own graveyard is watched");
        Count(t.Bob, ZoneType.Graveyard, "Grizzly Bears").Should().Be(1, "Bob's graveyard is not");
    }

    [Fact]
    public async Task SanctifierEnVec_ExilesOnlyBlackOrRedObjects()
    {
        var t = await BoltTheBears("Sanctifier en-Vec");

        Count(t.Alice, ZoneType.Exile, "Lightning Bolt").Should().Be(1, "a red spell would go to a graveyard");
        Count(t.Bob, ZoneType.Graveyard, "Grizzly Bears").Should().Be(1, "a green creature is not affected");
    }

    [Theory]
    [InlineData("Samurai of the Pale Curtain", "Grizzly Bears")]
    [InlineData("Dryad Militant", "Murder")]
    [InlineData("Sanctifier en-Vec", "Murder")]
    public async Task ACreatureThatLosesItsAbilities_ExilesNothing_UntilItHasThemAgain(string source, string watched)
    {
        // CR 611.3, 613.1f: the replacement is a static ability of the creature.
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var creature = game.Place(game.Alice, source);
        async Task<ICard> Cast(string name, string mana, object target)
        {
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue(name);
            await game.ResolveAsync();
            return card;
        }

        async Task<ZoneType> WhereItGoes()
        {
            var bears = game.Place(game.Bob, "Grizzly Bears");
            var murder = await Cast("Murder", "1BB", bears);
            return watched == "Murder" ? murder.Zone : bears.Zone;
        }

        (await WhereItGoes()).Should().Be(ZoneType.Exile);
        var aura = await Cast("Kenrith's Transformation", "1G", creature);
        (await WhereItGoes()).Should().Be(ZoneType.Graveyard);
        game.Leave(aura, ZoneType.Exile);
        (await WhereItGoes()).Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("Samurai of the Pale Curtain", false)]
    [InlineData("Samurai of the Pale Curtain", true)]
    [InlineData("Dryad Militant", false)]
    [InlineData("Dryad Militant", true)]
    [InlineData("Sanctifier en-Vec", false)]
    [InlineData("Sanctifier en-Vec", true)]
    public async Task ACreatureOrItsClone_InACopyOfTheGame_ExilesOnlyWhileItHasItsAbilities(string source, bool clone)
    {
        // CR 611.3, 613.1f, 707.2.
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var creature = game.Place(game.Alice, source);
        if (clone)
        {
            game.Script(game.Alice).QueueFromPile(creature);
            var copy = await game.EnterAsync(game.Alice, "Clone");
            await game.ResolveAsync();
            game.Leave(creature, ZoneType.Hand);
            creature = copy;
        }

        // A Samurai watches permanents; the others watch the card in hand.
        var from = source.StartsWith("Samurai", StringComparison.Ordinal) ? ZoneType.Battlefield : ZoneType.Hand;
        ICard Watched() => game.Place(game.Bob, from == ZoneType.Hand ? "Murder" : "Grizzly Bears", from);
        void Check(ZoneType expected)
        {
            var watched = Watched();
            var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
            using (fork.Game.EnterScope())
            {
                var twin = fork.State.CardMap[watched.InstanceId];
                fork.Game.Services.Zones.MoveCard(twin, from, ZoneType.Graveyard);
                twin.Zone.Should().Be(expected, "in the copy of the game");
            }

            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(watched, from, ZoneType.Graveyard);
            watched.Zone.Should().Be(expected, "in the game");
        }

        Check(ZoneType.Exile);
        var aura = game.Place(game.Alice, "Kenrith's Transformation", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, aura, creature)).Should().BeTrue();
        await game.ResolveAsync();
        Check(ZoneType.Graveyard);
        game.Leave(aura, ZoneType.Exile);
        Check(ZoneType.Exile);
    }
}
