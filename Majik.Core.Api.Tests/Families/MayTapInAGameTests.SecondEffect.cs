using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The five printed cards beside a second effect: what a permanent is, who controls it and what it does when it
/// taps are read as the payment is made (CR 613.1d, 109.5, 118.3), not from the card as printed.</summary>
public sealed partial class MayTapInAGameTests
{
    private const string Elk = "Kenrith's Transformation";
    private const string Vault = "Mutavault";
    private const string Village = "Treetop Village";

    private static void Enchant(TestGame game, Permanent host) =>
        ((Permanent)game.Place(game.Bob, Elk)).AttachTo(host);

    /// <summary>Alice animates <paramref name="land"/> in her main phase, by its own ability.</summary>
    private static void Animates(TestGame game, Permanent land)
    {
        var mana = Enumerable.Range(0, 2).Select(_ => (ICard)game.Place(game.Alice, "Forest")).ToArray();
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateAbility(ability, []));
        game.Script(game.Alice).QueueManaFrom(land.Name == Vault ? [mana[0]] : mana);
    }

    private static YesNo[] Offers(DecisionLog log) =>
        [.. log.Entries.Select(e => e.Decision).OfType<YesNo>().Where(q => q.Offer is not null)];

    public static TheoryData<string, string, bool, int> CurrentTypeCases()
    {
        var cases = new TheoryData<string, string, bool, int>();
        foreach (var seats in new[] { 2, 4 })
        {
            // A Citizen, or not: CR 205.3m, 613.1d.
            cases.Add(CivilServant.CardName, CivilServant.CardName, true, seats);
            cases.Add(CivilServant.CardName, CivilServant.CardName + "+elk", false, seats);
            cases.Add(CivilServant.CardName, Vault, false, seats);
            cases.Add(CivilServant.CardName, Vault + "+animated", true, seats);
            cases.Add(CivilServant.CardName, "Universal Automaton", true, seats);
            cases.Add(CivilServant.CardName, "Universal Automaton+elk", false, seats);
            // A creature that is not a Human.
            cases.Add(RedcapRaiders.CardName, "Thraben Inspector", false, seats);
            cases.Add(RedcapRaiders.CardName, "Thraben Inspector+elk", true, seats);
            cases.Add(RedcapRaiders.CardName, Vault + "+animated", false, seats);
            cases.Add(RedcapRaiders.CardName, Village, false, seats);
            cases.Add(RedcapRaiders.CardName, Village + "+animated", true, seats);
            cases.Add(RedcapRaiders.CardName, "Universal Automaton", false, seats);
            // Any creature.
            cases.Add(GravelgillScoundrel.CardName, Village, false, seats);
            cases.Add(GravelgillScoundrel.CardName, Village + "+animated", true, seats);
            cases.Add(GravelgillScoundrel.CardName, "Smuggler's Copter", false, seats);
            cases.Add(GravelgillScoundrel.CardName, "Smuggler's Copter+creature", true, seats);
            cases.Add(TidalTerror.CardName, Vault, false, seats);
            cases.Add(TidalTerror.CardName, Vault + "+animated", true, seats);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(CurrentTypeCases))]
    public async Task WhatPaysIsReadFromTheTypesInForceAtThePayment(string name, string payer, bool pays, int seats)
    {
        using var game = New(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var parts = payer.Split('+');
        var candidate = (Permanent)game.Place(game.Alice, parts[0]);
        // Tidal Terror taps two: one of them is always there.
        var second = name == TidalTerror.CardName ? (Permanent)game.Place(game.Alice, "Grizzly Bears") : null;
        if (parts is [_, "elk"]) Enchant(game, candidate);
        if (parts is [_, "animated"]) Animates(game, candidate);
        if (parts is [_, "creature"]) game.Services.Effects.Register(TypeEffects.AddType(candidate, CardType.Creature));
        // An opponent's eligible creature never pays.
        var theirs = (Permanent)game.Place(game.Bob, name);
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        if (pays) game.Script(game.Alice).QueueYesNo(true);
        var (power, toughness) = (source.GetEffectivePower(), source.GetEffectiveToughness());
        var observed = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            observed = true;
            var pump = pays && name is CivilServant.CardName or RedcapRaiders.CardName ? 1 : 0;
            Assert.Equal(power + pump, source.GetEffectivePower());
            Assert.Equal(toughness + (name == RedcapRaiders.CardName ? pump : 0), source.GetEffectiveToughness());
            Assert.Equal(pays && name == CivilServant.CardName, CombatAbilities.HasKeyword(source, "Lifelink"));
            Assert.Equal(pays && name == RedcapRaiders.CardName, CombatAbilities.HasKeyword(source, "Trample"));
            Assert.Equal(!pays || name is CivilServant.CardName or RedcapRaiders.CardName,
                BlockLegality.CanBlock(blocker, source, game.Services.Effects));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(observed);
        Assert.Equal(pays ? 1 : 0, Offers(log).Length);
        Assert.Equal(pays, candidate.IsTapped);
        if (second is not null) Assert.Equal(pays, second.IsTapped);
        Assert.False(theirs.IsTapped);
        // "This turn", "until end of turn": nothing is left of it (CR 514.2).
        Assert.True(BlockLegality.CanBlock(blocker, source, game.Services.Effects));
        Assert.Equal(power, source.GetEffectivePower());
        Assert.False(CombatAbilities.HasKeyword(source, "Lifelink"));
    }

    // CR 109.5, 110.2: the player who controls the attacker pays with creatures they control, whoever owns either.
    [Theory]
    [InlineData(CivilServant.CardName, CivilServant.CardName, 2)]
    [InlineData(CivilServant.CardName, CivilServant.CardName, 4)]
    [InlineData(GravelgillScoundrel.CardName, "Grizzly Bears", 2)]
    [InlineData(GravelgillScoundrel.CardName, "Grizzly Bears", 4)]
    [InlineData(RedcapRaiders.CardName, "Goblin Piker", 2)]
    [InlineData(RedcapRaiders.CardName, "Goblin Piker", 4)]
    [InlineData(TidalTerror.CardName, "Grizzly Bears", 2)]
    [InlineData(TidalTerror.CardName, "Grizzly Bears", 4)]
    public async Task AStolenAttackerIsPaidForByItsController(string name, string payer, int seats)
    {
        using var game = New(seats);
        var victim = game.Players[seats - 1];
        var source = ScenarioKit.Steal(game, victim, game.Alice, name);
        var count = name == TidalTerror.CardName ? 2 : 1;
        // One of what pays is stolen too; the owner keeps creatures that would do.
        var mine = Enumerable.Range(0, count)
            .Select(i => i == 0 ? ScenarioKit.Steal(game, victim, game.Alice, payer) : (Permanent)game.Place(game.Alice, payer)).ToArray();
        var kept = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(victim, payer)).ToArray();
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, victim)]));
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Alice, Assert.Single(Offers(log)).For);
        Assert.All(mine, p => Assert.True(p.IsTapped));
        Assert.All(kept, p => Assert.False(p.IsTapped));
    }

    // CR 707.2, 603.2: the copy has the ability; "another" leaves out the copy, not the card it copied.
    [Theory]
    [InlineData(CivilServant.CardName, 2)]
    [InlineData(CivilServant.CardName, 4)]
    [InlineData(GravelgillScoundrel.CardName, 2)]
    [InlineData(RedcapRaiders.CardName, 4)]
    public async Task ACloneIsPaidForWithTheCreatureItCopied(string name, int seats)
    {
        using var game = New(seats);
        var original = (Permanent)game.Place(game.Alice, name);
        game.Script(game.Alice).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        Assert.Equal(name, game.Services.Effects.Compute(clone).Name);
        game.Script(game.Alice).DiscardQueuedAnswers();
        clone.ClearSummoningSickness();
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(clone, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.Single(Offers(log));
        Assert.True(original.IsTapped);
    }

    // CR 118.3: two attackers fire; the one untapped Citizen pays for the first ability to resolve only.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneCreaturePaysForOneOfTwoAttackers(int seats)
    {
        using var game = New(seats);
        var attackers = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, CivilServant.CardName)).ToArray();
        var third = (Permanent)game.Place(game.Alice, CivilServant.CardName);
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, game.Bob))]));
        game.Script(game.Alice).QueueYesNo(true);
        int[] powers = [];
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            powers = [.. attackers.Select(a => a.GetEffectivePower()).Order()];
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Single(Offers(log));
        Assert.True(third.IsTapped);
        Assert.Equal([2, 3], powers);
        Assert.Equal(20 - 5, game.Bob.LifeTotal);
        Assert.Equal(20 + 3, game.Alice.LifeTotal);
    }

    // CR 613.1f, 603.2: an attacker that lost its abilities has nothing to trigger.
    [Theory]
    [InlineData(CivilServant.CardName)]
    [InlineData(GravelgillScoundrel.CardName)]
    [InlineData(RedcapRaiders.CardName)]
    [InlineData(TidalTerror.CardName)]
    public async Task AnAttackerWithoutItsAbilitiesOffersNothing(string name)
    {
        using var game = New(2);
        var source = (Permanent)game.Place(game.Alice, name);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Universal Automaton");
        game.Place(game.Alice, "Goblin Piker");
        Enchant(game, source);
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(Offers(log));
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    // CR 122.1d, 118.3: a creature tapped to pay keeps its stun counter; it does not untap in time to pay again.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStunnedPayerPaysOnceAndStaysTapped(int seats)
    {
        using var game = New(seats);
        var source = (Permanent)game.Place(game.Alice, GravelgillScoundrel.CardName);
        var payer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) CountersService.Add(payer, CounterType.Stun, 2);
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true);
        await game.RunTurnAsync(game.Alice);
        Assert.True(payer.IsTapped);
        Assert.Equal(2, payer.Counters.Count(CounterType.Stun));

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        await game.RunTurnAsync(game.Alice, 4);

        Assert.True(payer.IsTapped);
        Assert.Equal(1, payer.Counters.Count(CounterType.Stun));
        Assert.Single(Offers(log));
    }

    // The payment needs the attacker for nothing: gone, it is no longer "another", and nothing is pumped (CR 400.7, 608.2h).
    [Theory]
    [InlineData(CivilServant.CardName)]
    [InlineData(GravelgillScoundrel.CardName)]
    [InlineData(RedcapRaiders.CardName)]
    [InlineData(TidalTerror.CardName)]
    public async Task TheOfferStandsWhenTheAttackerHasLeft(string name)
    {
        using var game = New(4);
        var source = (Permanent)game.Place(game.Alice, name);
        var others = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice,
            name == CivilServant.CardName ? name : "Goblin Piker")).ToArray();
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.Single(Offers(log));
        Assert.Equal(name == TidalTerror.CardName ? 2 : 1, others.Count(p => p.IsTapped));
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 400.7: an attacker that left and came back is another creature: it can pay, and "this creature" is not it.
    [Theory]
    [InlineData(CivilServant.CardName)]
    [InlineData(GravelgillScoundrel.CardName)]
    public async Task AnAttackerThatCameBackIsAnotherCreature(string name)
    {
        using var game = New(2);
        var source = (Permanent)game.Place(game.Alice, name);
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var log = Watch(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(source, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });
        var observed = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            observed = true;
            Assert.Equal(name == CivilServant.CardName ? 2 : 1, source.GetEffectivePower());
            Assert.True(BlockLegality.CanBlock(blocker, source, game.Services.Effects));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.True(observed);
        Assert.Single(Offers(log));
        Assert.True(source.IsTapped);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 603.2, 109.5, 613.1d: Raff himself, a stolen creature and an animated land pay; a copied spell is not cast.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RaffTapsWhatAliceControlsForEachSpellSheCasts(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var raff = ScenarioKit.Steal(game, game.Bob, game.Alice, RaffWeatherlightStalwart.CardName);
        Assert.True(raff.HasSummoningSickness);
        var stolen = ScenarioKit.Steal(game, game.Bob, game.Alice, "Hill Giant");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var log = Watch(game);

        // An opponent's spell is not Alice's.
        await CastShock(game, game.Bob);
        await game.ResolveAsync();
        Assert.Empty(Offers(log));

        game.Script(game.Alice).QueueYesNo(true);
        var hand = game.Alice.Zones.Hand.Count;
        await CastShock(game, game.Alice);
        await game.ResolveAsync();
        Assert.Single(Offers(log));
        Assert.True(raff.IsTapped);
        Assert.True(stolen.IsTapped);
        Assert.False(bobs.IsTapped);
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);

        // One creature is not two; an animated land makes up the number.
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await CastShock(game, game.Alice);
        await game.ResolveAsync();
        Assert.Single(Offers(log));
        var vault = (Permanent)game.Place(game.Alice, Vault);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility)));
        await game.ResolveAsync();
        game.Script(game.Alice).QueueYesNo(true);
        hand = game.Alice.Zones.Hand.Count;
        await CastShock(game, game.Alice);
        await game.ResolveAsync();
        Assert.True(vault.IsTapped);
        Assert.True(bears.IsTapped);
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
    }

    // CR 611.2c, 613.1d: the group is what is a creature Alice controls as the ability resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RaffsPumpTakesTheCreaturesOfThatMoment(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var raff = (Permanent)game.Place(game.Alice, RaffWeatherlightStalwart.CardName);
        var vault = (Permanent)game.Place(game.Alice, Vault);
        var stolen = ScenarioKit.Steal(game, game.Bob, game.Alice, "Hill Giant");
        var elk = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Enchant(game, elk);
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility)));
        await game.ResolveAsync();
        game.AddMana(game.Alice, "3WW");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(raff.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        var late = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) stolen.ChangeController(game.Bob);

        foreach (var (p, power, toughness, vigilant) in new[]
            { (raff, 2, 4, true), (vault, 3, 3, true), (stolen, 4, 4, true), (elk, 4, 4, true), (bobs, 2, 2, false), (late, 2, 2, false) })
        {
            Assert.Equal((p.Name, power, toughness), (p.Name, p.GetEffectivePower(), p.GetEffectiveToughness()));
            Assert.Equal(vigilant, CombatAbilities.HasKeyword(p, "Vigilance"));
        }
        Assert.False(raff.IsTapped);
    }

    // The bot buys each printed effect with a creature it can spare, and buys nothing for an attacker that has gone.
    [Theory]
    [InlineData(CivilServant.CardName, true, false)]
    [InlineData(GravelgillScoundrel.CardName, true, false)]
    [InlineData(RedcapRaiders.CardName, true, false)]
    [InlineData(TidalTerror.CardName, true, false)]
    [InlineData(CivilServant.CardName, false, true)]
    [InlineData(GravelgillScoundrel.CardName, false, true)]
    [InlineData(RedcapRaiders.CardName, false, true)]
    [InlineData(TidalTerror.CardName, false, true)]
    [InlineData(CivilServant.CardName, false, false)]
    [InlineData(TidalTerror.CardName, false, false)]
    public async Task EachBotPaysForAnAttackerThatIsStillThere(string name, bool heuristic, bool leaves)
    {
        using var game = New(4);
        var source = (Permanent)game.Place(game.Alice, name);
        var count = name == TidalTerror.CardName ? 2 : 1;
        var others = Enumerable.Range(0, count + 1).Select(_ => (Permanent)game.Place(game.Alice,
            name == CivilServant.CardName ? name : "Goblin Piker")).ToArray();
        IPlayerAgent bot = heuristic ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic"));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            Assert.Contains(context.Stack.GetAll().OfType<TriggeredAbility>(), trigger => ReferenceEquals(trigger.Source, source));
            if (leaves) game.Leave(source, ZoneType.Graveyard);
            game.SetAgent(game.Alice, bot);
            return PriorityAction.Pass;
        });
        var log = Watch(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Single(Offers(log));
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(leaves ? 0 : count, others.Count(p => p.IsTapped));
    }
}
