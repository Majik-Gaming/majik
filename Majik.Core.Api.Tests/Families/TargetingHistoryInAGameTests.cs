using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every way a permanent becomes a target counts for "the first time each turn", and a copied game keeps the
/// spell that did it (CR 115.7, 603.2e, 707.10c).</summary>
[WholeCards.OwnCardRows("a temporary pump, lifelink and a new controller in the last known information of a death trigger")]
public sealed class TargetingHistoryInAGameTests
{
    private static TestGame Table(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null,
        playersGame: true);

    private static int Counters(Card card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private static async Task TargetWithSpell(TestGame game, Player caster, Card target)
    {
        Assert.True(await game.CastAsync(caster, SelfBecomesTargetEventGame.Hold(game, caster), target));
        await game.ResolveAsync();
    }

    private static void Redirect(TestGame game, Card target)
    {
        using var scope = game.Game.EnterScope();
        Assert.True(new TargetChange(game.Services.Stack.Top!, game.Context(game.Alice))
            .TryReplace(0, target, game.Services.EventBus));
    }

    private static async Task Announce(TestGame game) =>
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

    [Fact]
    public async Task AnActivatedAbilityIsTheFirstTime()
    {
        using var game = Table(2);
        var hero = game.Place(game.Alice, "Heartfire Hero");
        var mage = (Permanent)game.Place(game.Alice, "Blinding Mage");
        mage.ClearSummoningSickness();
        game.AddMana(game.Alice, "W");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(mage.Abilities.OfType<ActivatedAbility>()), hero));
        await game.ResolveAsync();
        Assert.Equal(1, Counters(hero));

        await TargetWithSpell(game, game.Alice, hero);
        Assert.Equal(1, Counters(hero));
    }

    // Nothing listens for targets here, so only the object itself can remember it.
    [Fact]
    public async Task ATriggeredAbilityAndACopyThatKeepsItsTargetAreRemembered()
    {
        using var game = Table(2);
        var chosen = game.Place(game.Alice, "Hill Giant");
        var other = game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueTargets([chosen]);
        await game.EnterAsync(game.Alice, "Flametongue Kavu");
        await Announce(game);
        Assert.Equal([game.Alice.Id], chosen.TargetsOnTurn(game.Game.TurnNumber)!.Actors);
        Assert.Null(other.TargetsOnTurn(game.Game.TurnNumber));
        await game.ResolveAsync();

        Assert.True(await game.CastAsync(game.Bob, SelfBecomesTargetEventGame.Hold(game, game.Bob), other));
        var stack = game.Services.Stack;
        using (game.Game.EnterScope())
            await SpellCopier.PushCopyOfTopSpellAsync(stack, stack.Top!, null, game.Context(game.Alice), game.Alice);
        var actors = other.TargetsOnTurn(game.Game.TurnNumber)!.Actors;
        Assert.Equal(2, actors.Count);
        Assert.Contains(game.Alice.Id, actors);
        Assert.Contains(game.Bob.Id, actors);
    }

    [Fact]
    public async Task AChangedTargetIsTheFirstTime()
    {
        using var game = Table(2);
        var hero = game.Place(game.Alice, "Heartfire Hero");
        Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice),
            game.Place(game.Alice, "Grizzly Bears")));
        Redirect(game, hero);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(hero));

        await TargetWithSpell(game, game.Alice, hero);
        Assert.Equal(1, Counters(hero));
    }

    // "You control" asks for the new controller's own first time, also of a targeting before the control change.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewControllerHasItsOwnFirstTime(bool targetedItBefore)
    {
        using var game = Table(4);
        var hero = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        await TargetWithSpell(game, targetedItBefore ? game.Bob : game.Players[^1], hero);
        await TargetWithSpell(game, game.Alice, hero);
        Assert.Equal(1, Counters(hero));

        hero.ChangeController(game.Bob);
        await TargetWithSpell(game, game.Bob, hero);
        Assert.Equal(targetedItBefore ? 1 : 2, Counters(hero));
    }

    [Fact]
    public async Task WithoutYouControlAnybodysFirstTimeCounts()
    {
        using var game = Table(4);
        var cub = game.Place(game.Alice, "Angelic Cub");
        await TargetWithSpell(game, game.Players[^1], cub);
        await TargetWithSpell(game, game.Alice, cub);
        await TargetWithSpell(game, game.Bob, cub);
        Assert.Equal(1, Counters(cub));

        game.SetTurn(game.Bob, turn: 2);
        await TargetWithSpell(game, game.Bob, cub);
        Assert.Equal(2, Counters(cub));
    }

    // CR 102.3: a teammate is not an opponent.
    [Theory]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task ATeammatesSpellIsNotAnOpponents(int seat, bool watched)
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true,
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty
                .Add(0, 1).Add(1, 2).Add(2, 1).Add(3, 2));
        var smasher = game.Place(game.Alice, "Reality Smasher");
        var caster = game.Players[seat];
        Assert.True(await game.CastAsync(caster, SelfBecomesTargetEventGame.Hold(game, caster), smasher));
        Assert.Equal(watched ? 1 : 0, game.Services.Triggers.PendingCount);
    }

    // CR 118.12a: the spell's own controller is asked, not the player who changed its target.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASpellAimedElsewhereAndRedirectedToSmasherIsWatched(bool pay)
    {
        using var game = Table(4);
        var smasher = (Permanent)game.Place(game.Alice, "Reality Smasher");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var spare = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var growth = game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Bob, "G");
        Assert.True(await game.CastAsync(game.Bob, growth, bears));
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        Redirect(game, smasher);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        game.Script(game.Bob).QueueYesNo(pay);
        game.Script(game.Bob).QueueFromHand(spare);
        await game.ResolveAsync();
        Assert.Equal(pay ? 8 : 5, smasher.GetEffectivePower());
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Hand, spare.Zone);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task ACopiedGameKeepsItsOwnTargetingSpell(bool pay, bool onTheStack)
    {
        using var game = Table(2);
        var smasher = game.Place(game.Alice, "Reality Smasher");
        var spare = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "1BB");
        Assert.True(await game.CastAsync(game.Bob, murder, smasher));
        if (onTheStack) await Announce(game);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueYesNo(pay);
                return script;
            },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.StackCopyIssues) + string.Join(", ", fork.State.OccurrenceIssues));
        var copied = (Card)fork.State.CopyOf(smasher);
        var copiedSpare = (Card)fork.State.CopyOf(spare);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Battlefield, copied.Zone);
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Hand, copiedSpare.Zone);

        // The other answer in the live game shows that neither game touched the other one's spell.
        Assert.Equal(ZoneType.Hand, spare.Zone);
        game.Script(game.Bob).QueueYesNo(!pay);
        game.Script(game.Bob).QueueFromHand(spare);
        await game.ResolveAsync();
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, smasher.Zone);
    }

    // CR 118.11, 614.6, 701.9a: a discard that goes to exile is still a discard, for the price and for each Investigator.
    [Fact]
    public async Task ADiscardThatGoesToExilePaysForSmasherAndIsInvestigatedOnce()
    {
        using var game = Table(2);
        var smasher = game.Place(game.Alice, "Reality Smasher");
        game.Place(game.Alice, "Leyline of the Void");
        game.Place(game.Alice, "Hostile Investigator");
        game.Place(game.Alice, "Hostile Investigator");
        var spare = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "1BB");
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueFromHand(spare);
        Assert.True(await game.CastAsync(game.Bob, murder, smasher));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spare.Zone);
        Assert.Equal(ZoneType.Graveyard, smasher.Zone);
        Assert.Equal(2, Clues());

        PlayerDiscardsEventGame.Discard(game, game.Bob, 1);
        await game.ResolveAsync();
        Assert.Equal(2, Clues());

        int Clues() => game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Clue Token");
    }

    // CR 608.2h: the power with a pump that ended with the creature, its lifelink and its last controller.
    [Theory]
    [InlineData("Heartfire Hero", true)]
    [InlineData("Juri, Master of the Revue", false)]
    [InlineData("Fireblade Charger", false)]
    public async Task DeathDamageComesFromTheCreatureAsItLastWas(string name, bool eachOpponent)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, name);
        foreach (var (aid, mana) in new[] { ("Lifelink", "W"), ("Giant Growth", "G") })
        {
            var card = game.Place(game.Alice, aid, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            Assert.True(await game.CastAsync(game.Alice, card, source));
            await game.ResolveAsync();
        }

        source.ChangeController(game.Bob);
        var power = source.GetEffectivePower();
        Assert.Equal(4 + Counters(source), power);
        game.Script(game.Bob).OtherTargets = _ => [game.Alice];
        var hits = game.Record<DamageDealtEvent>();
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(eachOpponent ? 3 : 1, hits.Count);
        Assert.All(hits, hit => Assert.Same(source, hit.SourceCard));
        Assert.Equal(20 + power * hits.Count, game.Bob.LifeTotal);
        foreach (var seat in game.Players.Where(seat => seat != game.Bob))
            Assert.Equal(eachOpponent || seat == game.Alice ? 20 - power : 20, seat.LifeTotal);
    }
}
