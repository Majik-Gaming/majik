using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class EndStepAndOwnReturnReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GoblinPyromancerPumpsTheGoblinsPresentAndDestroysEveryPlayersAtAnyEndStep(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var mine = (Permanent)game.Place(you, "Goblin Piledriver");
        var theirs = (Permanent)game.Place(foe, "Goblin Piledriver");
        var changeling = (Permanent)game.Place(foe, "Universal Automaton");
        var bear = (Permanent)game.Place(foe, "Grizzly Bears");
        var pyromancer = (Permanent)await game.EnterAsync(you, "Goblin Pyromancer");
        await game.ResolveAsync();
        var late = (Permanent)game.Place(you, "Goblin Piledriver");

        // Rule 611.2c: the group is fixed as the trigger resolves, the Pyromancer in it.
        Assert.Equal([4, 4, 4, 2, 5, 1], new[] { mine, theirs, changeling, bear, pyromancer, late }
            .Select(card => card.GetEffectivePower()));

        var kindred = game.Place(foe, "Boggart Shenanigans");
        ((Permanent)game.Place(foe, "Darksteel Plate")).AttachTo(theirs);
        game.Script(foe).QueueTargets([you]);
        game.Script(foe).QueueYesNo(false);
        game.SetTurn(foe, StepStateType.PostCombatMain, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        // Rules 513.1a, 701.8a and 702.12b: another player's turn too, a Goblin that is no creature too.
        Assert.All(new[] { mine, changeling, pyromancer, late, kindred }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield), (theirs.Zone, bear.Zone));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoblinPyromancerDestroysNothingOnceItHasLeftUnlessItsTriggerWaits(bool triggered)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var goblin = game.Place(game.Alice, "Goblin Piledriver");
        var pyromancer = (Permanent)await game.EnterAsync(game.Alice, "Goblin Pyromancer");
        await game.ResolveAsync();
        if (!triggered) game.Leave(pyromancer, ZoneType.Hand);
        else
            game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
            {
                if (pyromancer.IsPresentOnBattlefield) game.Leave(pyromancer, ZoneType.Hand);
                return Majik.Core.Players.Agents.PriorityAction.Pass;
            });
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, pyromancer.Zone);
        Assert.Equal(triggered ? ZoneType.Graveyard : ZoneType.Battlefield, goblin.Zone); // Rule 113.7a.
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SireOfInsanityEmptiesEveryHandInTurnOrderAndMadnessStillApplies(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var active = game.Bob;
        game.Place(game.Alice, "Sire of Insanity");
        foreach (var player in game.Players)
        {
            game.Place(player, "Forest", ZoneType.Hand);
            game.Place(player, "Mind Stone", ZoneType.Hand);
        }
        var temper = game.Place(active, "Fiery Temper", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(active, StepStateType.PostCombatMain, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        Assert.All(game.Players, player => Assert.Empty(player.Zones.Hand.GetCards()));
        // Rules 101.4 and 702.35a: the active player first, and a card with madness goes to exile.
        var discards = moves.Where(move => move.FromZone == ZoneType.Hand).ToArray();
        Assert.Equal(game.Players.Skip(1).Append(game.Alice), discards.Select(move => move.Card.Owner!).Distinct());
        Assert.Equal(ZoneType.Exile, Assert.Single(discards, move => move.Card == temper).ToZone);
    }

    [Theory]
    [InlineData("Lucky the Pizza Dog", 2)]
    [InlineData("Lucky the Pizza Dog", 4)]
    [InlineData("Regal Bloodlord", 2)]
    [InlineData("Regal Bloodlord", 4)]
    public async Task TheEndStepAsksWhetherItsControllerGainedLifeBeforeItBegan(string name, int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        game.SetTurn(game.Bob, StepStateType.PostCombatMain, turn: 2);
        using (game.Game.EnterScope()) game.Bob.GainLife(3);
        await End();
        Assert.Equal(0, Rewards()); // Rule 603.4: another player's gain.

        await game.EnterAsync(you, "Angel of Mercy");
        await game.ResolveAsync();
        Assert.Equal((23, 0), (you.LifeTotal, Rewards())); // Rule 513.2: the beginning has passed.

        await End();
        Assert.Equal(1, Rewards());
        if (name == "Regal Bloodlord")
        {
            var bat = Assert.Single(Tokens());
            Assert.Equal((1, 1), bat.PrintedPowerToughness);
            Assert.True(bat.HasSubtype(CardSubtype.Bat) && bat.HasEffectiveKeyword("Flying"));
        }

        async Task End()
        {
            await game.BeginStepAsync(StepStateType.End);
            await game.ResolveAsync();
        }
        int Rewards() => source.Counters.Count(CounterType.PlusOnePlusOne) + Tokens().Length;
        Permanent[] Tokens() => [.. you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LuckyMakesOneFoodForEachCatDogOrHeroSpellOfItsController(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        game.Place(game.Alice, "Lucky the Pizza Dog");
        foreach (var (player, name, mana, foods) in new[]
        {
            (game.Alice, "Isamaru, Hound of Konda", "W", 1), (game.Alice, "Savannah Lions", "W", 2),
            (game.Alice, "Black Widow, Daring Operative", "CCCCB", 3),
            (game.Alice, "Universal Automaton", "C", 4), // Every kind at once is still one spell (Rule 603.2c).
            (game.Alice, "Grizzly Bears", "GG", 4), (game.Bob, "Isamaru, Hound of Konda", "W", 4),
        })
        {
            game.SetTurn(player);
            var spell = game.Place(player, name, ZoneType.Hand);
            game.AddMana(player, mana);
            Assert.True(await game.CastAsync(player, spell));
            await game.ResolveAsync();
            Assert.Equal((name, foods, 0), (name, Foods(game.Alice), game.Players.Skip(1).Sum(Foods)));
        }

        static int Foods(Player player) =>
            player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.HasSubtype(CardSubtype.Food));
    }

    [Theory]
    [InlineData("Selenia, Dark Angel", "", 2, 2)]
    [InlineData("Selenia, Dark Angel", "", 2, 4)]
    [InlineData("Wydwen, the Biting Gale", "UB", 1, 2)]
    [InlineData("Wydwen, the Biting Gale", "UB", 1, 4)]
    public async Task TheLifeIsPaidFirstAndTheAbilityReturnsOnlyThatObjectToItsOwner(string name, string mana, int life, int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe, StepStateType.Upkeep);

        var first = Put();
        var withTooLittle = life - 1;
        if (withTooLittle > 0)
        {
            using (game.Game.EnterScope()) you.LoseLife(20 - withTooLittle);
            Assert.False(await game.ActivateAsync(you, Return(first))); // Rule 119.4.
            using (game.Game.EnterScope()) you.GainLife(20 - withTooLittle);
        }
        game.AddMana(you, mana + mana);
        Assert.False(await game.ActivateAsync(foe, Return(first)));
        Assert.True(await game.ActivateAsync(you, Return(first)));
        Assert.True(await game.ActivateAsync(you, Return(first)));
        Assert.Equal((20 - 2 * life, ZoneType.Battlefield), (you.LifeTotal, first.Zone));
        await game.ResolveAsync(); // The second one to resolve finds nothing (Rule 400.7).
        Assert.Contains(first, you.Zones.Hand.GetCards());

        var stolen = Put();
        stolen.ChangeController(foe);
        game.AddMana(foe, mana);
        Assert.True(await game.ActivateAsync(foe, Return(stolen)));
        await game.ResolveAsync();
        Assert.Contains(stolen, you.Zones.Hand.GetCards());
        Assert.Equal(20 - life, foe.LifeTotal);

        var dead = Put();
        game.AddMana(you, mana);
        Assert.True(await game.ActivateAsync(you, Return(dead)));
        game.Leave(dead, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, dead.Zone);

        Permanent Put() => (Permanent)game.Place(you, name);
        static ActivatedAbility Return(Permanent card) => Assert.Single(card.Abilities.OfType<ActivatedAbility>());
    }
}
