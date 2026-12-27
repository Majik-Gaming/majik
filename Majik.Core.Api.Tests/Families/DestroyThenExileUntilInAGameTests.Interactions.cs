using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DestroyThenExileUntilInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(3, false)]
    [ProvesFamily(ProofFamily, Scenario.Copy, Partition = Partition)]
    [ProvesFamily(ProofFamily, Scenario.ThreeSeats, Partition = Partition)]
    public Task CopiesResolveForTheControllersOfTheirOwnTargets(int seats, bool blink) => PlayDemonstrate(seats, blink);

    internal static async Task PlayDemonstrate(int seats, bool blink = false)
    {
        using var floor = seats > 2 ? TestGame.AtLeastSeats(seats) : null;
        using var game = new TestGame(playersGame: true);
        var (alice, bob) = (game.Alice, game.Bob);
        var third = seats == 2 ? bob : game.Carol;
        game.SetTurn(alice);
        game.Place(alice, "Rest in Peace");
        var originalTarget = game.Place(bob, "Centaur Courser");
        var ownCopyTarget = game.Place(third, "Hill Giant");
        var otherCopyTarget = game.Place(alice, "Ornithopter");
        var originalHit = OnTop(game, bob, "Grizzly Bears");
        var ownCopyHit = OnTop(game, third, "Craw Wurm");
        var otherCopyHit = OnTop(game, alice, "Wind Drake");
        var copies = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await ScenarioKit.Cast(game, alice, Flourish, "2R", originalTarget);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([ownCopyTarget]);
        game.Script(alice).QueueChoice(_ => [bob]);
        game.Script(bob).QueueTargets([otherCopyTarget]);
        game.Script(alice).QueueYesNo(true);
        game.Script(third).QueueYesNo(true);
        game.Script(bob).QueueYesNo(true);
        if (blink)
        {
            var flicker = game.Place(alice, "Flicker of Fate", ZoneType.Hand);
            game.AddMana(alice, "1W");
            game.Services.EventBus.Subscribe<SpellCopiedEvent>(copy =>
            {
                if (copy.Spell.Controller != bob) return;
                game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                {
                    game.Script(alice).QueueTargets([originalTarget]);
                    return new PriorityAction.CastSpell(flicker, []);
                });
            });
        }

        await game.ResolveAsync();

        copies.Select(copy => copy.Spell.Controller).Should().Equal(alice, bob);
        copies.Select(copy => Assert.Single(((Spell)copy.Spell).ChosenTargets)).Should().Equal(ownCopyTarget, otherCopyTarget);
        otherCopyTarget.Zone.Should().Be(ZoneType.Exile);
        ownCopyTarget.Zone.Should().Be(ZoneType.Exile);
        originalTarget.Zone.Should().Be(blink ? ZoneType.Battlefield : ZoneType.Exile);
        otherCopyHit.Zone.Should().Be(ZoneType.Battlefield);
        ownCopyHit.Zone.Should().Be(ZoneType.Battlefield);
        originalHit.Zone.Should().Be(blink ? ZoneType.Library : ZoneType.Battlefield);
        var found = blink ? new[] { otherCopyHit, ownCopyHit } : [otherCopyHit, ownCopyHit, originalHit];
        var castFound = casts.Select(cast => (Spell)cast.Spell).Where(spell => found.Contains(spell.Card)).ToArray();
        castFound.Select(spell => spell.Card).Should().Equal(found);
        castFound.Should().OnlyContain(spell => spell.ManaSpent.Total == 0 && spell.Controller == spell.Card.Owner);
    }

    [Fact]
    public async Task RegenerationConsumesItsShieldWithoutStartingTheWalk()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "River Boa");
        target.AddRegenerationShield();
        var hit = OnTop(game, game.Bob, "Grizzly Bears");

        await CastAndResolve(game, target);

        target.Zone.Should().Be(ZoneType.Battlefield);
        target.IsTapped.Should().BeTrue();
        target.RegenerationShieldCount.Should().Be(0);
        hit.Zone.Should().Be(ZoneType.Library);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(100, false)]
    [InlineData(100, true)]
    public async Task TheWalkVisitsEachTopLandOnceAndStopsAtTheHitOrEmptyLibrary(int lands, bool hasHit)
    {
        using var game = new TestGame();
        var template = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var token = Assert.IsAssignableFrom<Card>(Assert.Single(TokenFactory.CreateCopies(template, game.Bob)));
        var hit = hasHit ? OnTop(game, game.Bob, "Hill Giant") : null;
        var land = Enumerable.Range(0, lands).Select(_ => OnTop(game, game.Bob, "Forest")).ToArray();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Bob).QueueYesNo(false);

        await CastAndResolve(game, token);

        game.Bob.Zones.Library.Count.Should().Be(0);
        var exiled = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
            .Select(move => move.Card).ToArray();
        var expected = hit is null ? land.Reverse() : land.Reverse().Append(hit);
        exiled.Should().Equal(expected);
        game.Bob.Zones.Battlefield.CardsView.Should().NotContain(token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacementCanStopProgressOrRedirectAHitAndContinue(bool prevent)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        var hit = OnTop(game, game.Bob, "Hill Giant");
        var first = OnTop(game, game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == first && move.ToZone == ZoneType.Exile,
            (move, _) => prevent ? null : move with { ToZone = ZoneType.Graveyard }));
        game.Script(game.Bob).QueueYesNo(false);

        await CastAndResolve(game, target);

        first.Zone.Should().Be(prevent ? ZoneType.Library : ZoneType.Graveyard);
        hit.Zone.Should().Be(prevent ? ZoneType.Library : ZoneType.Exile);
    }

    [Fact]
    public async Task AFreeCastOfferCannotFollowTheCardOutOfExileAndBack()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        var hit = OnTop(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).OtherOptionalAnswer = () =>
        {
            var exiled = hit.Ref;
            game.Services.Zones.MoveCard(hit, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(hit, ZoneType.Graveyard, ZoneType.Exile);
            hit.Ref.Should().NotBe(exiled);
            return true;
        };

        await CastAndResolve(game, target);

        hit.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachBotUsesItsCastJudgeWhenTheRevealedSpellIsOffered(bool desktop)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        var hit = OnTop(game, game.Bob, "Grizzly Bears");
        game.SetAgent(game.Bob, desktop ? Majik.Bot.BotSeat.Create(game.Bob, "Burn", seed: 1) : new HeuristicBotAgent());

        await CastAndResolve(game, target);

        hit.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsDemonstrateOnlyWhenTheAdditionalRemovalOutweighsTheReply(bool desktop, bool accept)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(alice);
        var original = game.Place(bob, "Grizzly Bears");
        var additional = game.Place(carol, "Hill Giant");
        var exposed = game.Place(alice, accept ? "Ornithopter" : "Craw Wurm");
        var bobHit = OnTop(game, bob, "Wind Drake");
        var carolHit = OnTop(game, carol, "Centaur Courser");
        var aliceHit = OnTop(game, alice, "Forest");

        await ScenarioKit.Cast(game, alice, Flourish, "2R", original);
        foreach (var player in game.Players)
            game.SetAgent(player, desktop ? Majik.Bot.BotSeat.Create(player, "Burn", seed: 1) : new HeuristicBotAgent());
        var copies = game.Record<SpellCopiedEvent>();

        await game.ResolveAsync();

        original.Zone.Should().Be(ZoneType.Graveyard);
        bobHit.Zone.Should().Be(ZoneType.Battlefield);
        exposed.Zone.Should().Be(ZoneType.Battlefield);
        aliceHit.Zone.Should().Be(ZoneType.Library);
        if (accept)
        {
            copies.Select(copy => copy.Spell.Controller).Should().Equal(alice, carol);
            copies.Select(copy => Assert.Single(((Spell)copy.Spell).ChosenTargets)).Should().Equal(additional, original);
            additional.Zone.Should().Be(ZoneType.Graveyard);
            carolHit.Zone.Should().Be(ZoneType.Battlefield);
        }
        else
        {
            copies.Should().BeEmpty();
            additional.Zone.Should().Be(ZoneType.Battlefield);
            carolHit.Zone.Should().Be(ZoneType.Library);
        }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimTheDoublecastCopyAtASecondOpposingPermanent(bool desktop)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(alice);
        var first = game.Place(bob, "Grizzly Bears");
        var second = game.Place(carol, "Hill Giant");
        var exposed = game.Place(alice, "Craw Wurm");
        OnTop(game, alice, "Forest");

        await ScenarioKit.Cast(game, alice, "Doublecast", "RR");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, alice, Flourish, "2R", first);
        var copies = game.Record<SpellCopiedEvent>();
        game.SetAgent(alice, desktop ? Majik.Bot.BotSeat.Create(alice, "Burn", seed: 1) : new HeuristicBotAgent());

        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        copy.Controller.Should().BeSameAs(alice);
        Assert.Single(copy.ChosenTargets).Should().BeSameAs(second);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
        exposed.Zone.Should().Be(ZoneType.Battlefield);
    }

}
