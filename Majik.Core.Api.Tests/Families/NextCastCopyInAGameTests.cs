using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NextCastCopyInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TwoRegistrationsWaitForTheSameCastAndOneCopiesItAfterItIsCountered(int seats)
    {
        using var game = Table(seats);
        var copies = game.Record<SpellCopiedEvent>();

        // The instant can resolve above Doublecast before either delayed trigger exists.
        await ScenarioKit.Cast(game, game.Alice, "Doublecast", "RR");
        await ScenarioKit.Cast(game, game.Alice, "Teach by Example", "RR");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Grizzly Bears", "1G");
        await ScenarioKit.Cast(game, game.Bob, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Empty(copies);

        game.Script(game.Alice).QueueX(3);
        var original = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, "Blaze", ZoneType.Hand), "3R", game.Bob);
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)),
            game.Context(game.Alice));
        var triggers = stack.GetAll().OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, triggers.Length);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        await ScenarioKit.Cast(game, game.Bob, "Disallow", "1UU",
            stack.TargetableOnStack().Single(entry => Majik.Core.Stack.StackEntry.Unwrap(entry) == triggers[^1]));
        var newTarget = game.Players[^1];
        game.Script(game.Alice).QueueTargets([newTarget]);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Same(game.Alice, copy.Controller);
        Assert.Same(newTarget, Assert.Single(copy.ChosenTargets));
        Assert.Equal(3, copy.ChosenX);
        Assert.Equal(17, newTarget.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
        Assert.Equal(4, game.Alice.SpellsCastThisTurn);

        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Single(copies);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothPrintedWaysOfCastingGalvanicIterationWorkAndFlashbackExilesIt(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var copies = game.Record<SpellCopiedEvent>();
        var iteration = await ScenarioKit.Cast(game, you, "Galvanic Iteration", "UR");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, you, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Same(you, Assert.Single(copies).Spell.Controller);
        Assert.Equal(ZoneType.Graveyard, iteration.Zone);

        // Dark Ritual leaves six black mana. The printed flashback still requires both colors.
        game.AddMana(you, "U");
        Assert.Empty(GroupFlashbackInAGameTests.Offers(game, you, iteration));
        game.AddMana(you, "R");
        var offer = Assert.Single(GroupFlashbackInAGameTests.Offers(game, you, iteration));
        var flashback = Assert.IsType<FlashbackAlternativeCost>(offer.AlternativeCost);
        Assert.Equal("{1}{U}{R}", flashback.AlternativeManaCost.ToBraceString());
        Assert.True(await game.ActAsync(you, offer));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, iteration.Zone);
        Assert.Empty(GroupFlashbackInAGameTests.Offers(game, you, iteration));
        await ScenarioKit.Cast(game, you, "Shock", "R", game.Bob);
        game.Script(you).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(2, copies.Count);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyPutOnTheStackDoesNotConsumeTheRegistration(bool useThisTurn)
    {
        using var game = Table(4);
        var copies = game.Record<SpellCopiedEvent>();
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Dark Ritual", ZoneType.Hand), "B");
        await ScenarioKit.Cast(game, game.Alice, "Reverberate", "RR", original);
        await ScenarioKit.Cast(game, game.Alice, "Teach by Example", "UR");
        await game.ResolveAsync();
        Assert.Same(game.Alice, Assert.Single(copies).Spell.Controller);

        if (!useThisTurn)
        {
            await game.RunTurnAsync(game.Alice);
            game.SetTurn(game.Alice, turn: 2);
        }
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        if (useThisTurn) game.Script(game.Alice).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(useThisTurn ? 2 : 1, copies.Count);
        Assert.Equal(useThisTurn ? 16 : 18, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ACancelledCastDoesNotUseTheRegistration()
    {
        using var game = Table(2);
        await ScenarioKit.Cast(game, game.Alice, "Doublecast", "RR");
        await game.ResolveAsync();
        var copies = game.Record<SpellCopiedEvent>();
        game.Place(game.Alice, "Mountain");
        var cancelled = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, cancelled, game.Bob));
        Assert.Equal(ZoneType.Hand, cancelled.Zone);
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Single(copies);
    }

    [Fact]
    public async Task ConcedingDuringTheOptionalRetargetReoffersTheRemainingPlayers()
    {
        using var game = Table(4);
        await ScenarioKit.Cast(game, game.Alice, "Doublecast", "RR");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        var copies = game.Record<SpellCopiedEvent>();
        Task? concession = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            if (concession is not null)
            {
                Assert.DoesNotContain(game.Bob, request.LegalCandidates);
                return [game.Carol];
            }
            Assert.Contains(game.Bob, request.LegalCandidates);
            concession = game.Game.ConcedeWhenNextChecked(game.Bob);
            return [];
        };
        await game.ResolveAsync();
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Single(copies);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task EachOfThirtyRegistrationsFiresOnce()
    {
        using var game = Table(4);
        var copies = game.Record<SpellCopiedEvent>();
        for (var i = 0; i < 30; i++)
            await ScenarioKit.Cast(game, game.Alice, "Teach by Example", "UR");
        await game.ResolveAsync();
        Assert.Empty(copies);
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Equal(30, copies.Count);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }
}
