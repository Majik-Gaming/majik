using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ExileAndManifestFamily.FamilyName)]
public sealed class RealityShiftInAGameTests
{
    private const string Shift = "Reality Shift";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Shift;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsControllerAtResolutionManifestsTheirTopCard(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var controller = fourSeats ? game.Carol : game.Alice;
        var top = game.Place(controller, "Island", ZoneType.Library);
        var next = game.Place(controller, "Mountain", ZoneType.Library);
        var otherLibrary = game.Place(game.Bob, "Forest", ZoneType.Library);
        var moves = game.Record<CardMovedEvent>();

        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        game.Services.Effects.Register(ControlEffects.Gain(victim, controller));
        Assert.Same(controller, victim.Controller);
        await game.ResolveAsync();

        Assert.Contains(victim, game.Bob.Zones.Exile.GetCards());
        Assert.Contains(otherLibrary, game.Bob.Zones.Library.GetCards());
        Assert.Same(next, Assert.Single(controller.Zones.Library.GetCards()));
        var entered = Assert.Single(controller.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        Assert.Same(controller, entered.Controller);
        Assert.Same(controller, entered.Owner);
        Assert.Same(top, SeatCardView.RepresentedCard(entered));
        Assert.True(entered.IsFaceDown);
        Assert.Equal(2, ((Creature)entered).Power);
        Assert.Equal(2, ((Creature)entered).Toughness);
        Assert.Collection(moves.Where(move => move.Card == victim || move.Card == entered),
            exile => Assert.Equal((victim, ZoneType.Battlefield, ZoneType.Exile), (exile.Card, exile.FromZone, exile.ToZone)),
            manifest => Assert.Equal((entered, ZoneType.Library, ZoneType.Battlefield), (manifest.Card, manifest.FromZone, manifest.ToZone)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheManifestedCreatureTurnsFaceUpAsTheSamePermanent(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var controller = fourSeats ? game.Carol : game.Bob;
        var victim = game.Place(controller, "Grizzly Bears");
        var top = (Permanent)game.Place(controller, "Hill Giant", ZoneType.Library);
        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        await game.ResolveAsync();
        var manifested = Assert.Single(controller.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        Assert.Same(top, manifested);
        manifested.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var (id, stamped) = (manifested.InstanceId, manifested.Timestamp);
        var moves = game.Record<CardMovedEvent>();
        var turned = game.Record<PermanentTurnedFaceUp>();

        game.AddMana(controller, "{3}{R}");
        Assert.True(await game.ActAsync(controller, new PriorityAction.TurnFaceUp(manifested)));

        Assert.Same(manifested, Assert.Single(controller.Zones.Battlefield.GetCards()));
        Assert.False(manifested.IsFaceDown);
        Assert.Equal("Hill Giant", manifested.Name);
        Assert.Equal(id, manifested.InstanceId);
        Assert.True(manifested.Timestamp > stamped, "CR 613.7f");
        Assert.Equal((4, 4), (((Creature)manifested).Power, ((Creature)manifested).Toughness));
        Assert.Empty(moves);
        Assert.Equal(id, Assert.Single(turned).CardId);
    }

    [Fact]
    public async Task ItCannotBeCastWithOnlyANoncreature()
    {
        using var game = new TestGame(playersGame: true);
        var land = game.Place(game.Bob, "Forest");
        var spell = game.Place(game.Alice, Shift, ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        var script = game.Script(game.Alice);
        script.OtherTargets = request => request.LegalCandidates.Take(1).ToArray();

        Assert.False(await game.CastAsync(game.Alice, spell));
        Assert.Empty(Assert.Single(script.TargetRequestsSeen).LegalCandidates);
        Assert.Contains(spell, game.Alice.Zones.Hand.GetCards());
        Assert.Contains(land, game.Bob.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacedExileStillManifestsForTheTargetController(bool stays)
    {
        using var game = new TestGame(playersGame: true);
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var top = game.Place(game.Alice, "Hill Giant", ZoneType.Library);
        game.Services.Effects.Register(ControlEffects.Gain(victim, game.Alice));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, victim) && move.ToZone == ZoneType.Exile,
            (move, _) => stays ? null : move with { ToZone = ZoneType.Graveyard }));

        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        await game.ResolveAsync();

        Assert.Equal(stays ? ZoneType.Battlefield : ZoneType.Graveyard, victim.Zone);
        var manifested = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        Assert.Same(top, SeatCardView.RepresentedCard(manifested));
        Assert.Same(game.Alice, manifested.Owner);
    }

    [Fact]
    public async Task AStackedCopyOfTheGameManifestsItsOwnPhysicalCard()
    {
        using var live = new TestGame(playersGame: true);
        var victim = live.Place(live.Bob, "Grizzly Bears");
        var top = live.Place(live.Bob, "Hill Giant", ZoneType.Library);
        await Cast(live, live.Alice, Shift, "{1}{U}", victim);

        var fork = SandboxGame.From(live.Players, new GameRandom(34836),
            _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var forkTop = fork.State.CardMap[top.InstanceId];
        var forkVictim = fork.State.CardMap[victim.InstanceId];
        var forkBob = fork.Game.Players.Single(player => player.Name == live.Bob.Name);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Contains(forkVictim, forkBob.Zones.Exile.GetCards());
        var entered = Assert.Single(forkBob.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        Assert.Same(forkBob, entered.Owner);
        Assert.Same(forkTop, SeatCardView.RepresentedCard(entered));
        Assert.NotSame(top, SeatCardView.RepresentedCard(entered));
        Assert.Contains(victim, live.Bob.Zones.Battlefield.GetCards());
        Assert.Contains(top, live.Bob.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManifestWaitsForAnActualChoiceByTheEnteringCardsController(bool redirect)
    {
        using var game = new TestGame(playersGame: true);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var top = game.Place(game.Bob, "Hill Giant", ZoneType.Library);
        const string question = "Redirect the face-down entry?";
        game.Script(game.Bob).QueueYesNo(redirect);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move is { ToZone: ZoneType.Battlefield, Card: ManifestedCreature wrapper }
                && ReferenceEquals(SeatCardView.RepresentedCard(wrapper), top),
            (move, _) => move,
            async (move, _, context) =>
            {
                Assert.Contains(victim, game.Bob.Zones.Exile.GetCards());
                var player = Assert.IsType<Player>(move.Controller);
                var moveAway = await context.Decisions.MayAsync(player, context.Game, question, BotIntent.None, Shift, context.Ct);
                return moveAway ? move with { ToZone = ZoneType.Exile } : move;
            }));

        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        await game.ResolveAsync();

        Assert.Contains(question, game.Script(game.Bob).YesNoAsked);
        Assert.DoesNotContain(question, game.Script(game.Alice).YesNoAsked);
        Assert.DoesNotContain(top, game.Bob.Zones.Library.GetCards());
        if (redirect)
        {
            Assert.Contains(top, game.Bob.Zones.Exile.GetCards());
            Assert.DoesNotContain(game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        }
        else
        {
            var entered = Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
            Assert.Same(top, SeatCardView.RepresentedCard(entered));
            Assert.Same(game.Bob, entered.Owner);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManifestEntryUsesTheAffectedPlayersReplacementOrder(bool exile)
    {
        using var game = new TestGame(playersGame: true);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var top = game.Place(game.Bob, "Hill Giant", ZoneType.Library);
        var script = game.Script(game.Bob);
        foreach (var destination in new[] { ZoneType.Exile, ZoneType.Graveyard })
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.ToZone == ZoneType.Battlefield && move.Card is ManifestedCreature wrapper
                    && SeatCardView.RepresentedCard(wrapper) == top,
                (move, _) => move with { ToZone = destination }, oneShot: false, tag: destination.ToString()));
        }
        script.QueueReplacementOrder(exile ? 0 : 1);
        var moves = game.Record<CardMovedEvent>();

        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        await game.ResolveAsync();

        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
        var expected = exile ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.Contains(top, game.Bob.Zones.GetZone(expected).GetCards());
        Assert.Single(moves, move => move.Card == top && move.FromZone == ZoneType.Library && move.ToZone == expected);
        Assert.DoesNotContain(moves, move => move.Card is ManifestedCreature);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyLibraryStillAllowsExileAndAnIllegalTargetStopsTheSpell(bool illegal)
    {
        using var game = new TestGame(playersGame: true);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var top = illegal ? game.Place(game.Bob, "Hill Giant", ZoneType.Library) : null;
        var countered = game.Record<SpellCounteredEvent>();

        await Cast(game, game.Alice, Shift, "{1}{U}", victim);
        if (illegal) await Cast(game, game.Bob, "Swords to Plowshares", "{W}", victim);
        await game.ResolveAsync();

        Assert.DoesNotContain(game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsFaceDown);
        if (top is null)
        {
            Assert.Contains(victim, game.Bob.Zones.Exile.GetCards());
            Assert.Empty(countered);
        }
        else
        {
            Assert.Contains(top, game.Bob.Zones.Library.GetCards());
            Assert.Contains(victim, game.Bob.Zones.Exile.GetCards());
            Assert.Equal(SpellCounterReason.AllTargetsIllegal, Assert.Single(countered).Reason);
        }
    }

    private static async Task Cast(TestGame game, Player caster, string name, string cost, ICard target)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, cost);
        Assert.True(await game.CastAsync(caster, spell, target));
    }
}
