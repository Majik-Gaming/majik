using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "In-game release proofs")]
[PlaysFamily(CounterDamagePreventionFamily.FamilyName, DamageSuppressionFamily.FamilyName)]
public sealed class DamageHInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name switch
    {
        "Excruciator" or "Frenzied Baloth" => new DamageHInAGameTests().StaticSuppressionTracksTheSourceAndTheKindOfDamage(name, 2),
        "Leyline of Punishment" => new DamageHInAGameTests().LeylineStopsPreventionAndLifeGainForEveryone(name, 2),
        "Oathsworn Knight" or "Undergrowth Champion" => ConditionalCounterPrevention(name),
        "Ugin's Conjurant" => ConjurantSpendsACounterForEachPoint(),
        "Phantom Nishoba" => new DamageHInAGameTests().PhantomPreventionContinuesAfterTheLastCounter(name, 2, 7),
        _ => new DamageHInAGameTests().PhantomPreventionContinuesAfterTheLastCounter(name, 2,
            name == "Phantom Wurm" ? 4 : name is "Phantom Flock" or "Phantom Centaur" ? 3 : 2),
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static bool Selects(CardEntity card) => card.Name is
        "Phantom Nomad" or "Phantom Tiger" or "Phantom Flock" or "Phantom Wurm"
        or "Phantom Centaur" or "Phantom Nantuko" or "Excruciator" or "Frenzied Baloth"
        or "Oathsworn Knight" or "Phantom Nishoba" or "Ugin's Conjurant" or "Undergrowth Champion"
        or "Leyline of Punishment";

    [Theory]
    [InlineData("Oathsworn Knight", false)]
    [InlineData("Ugin's Conjurant", true)]
    public async Task TheGameRejectsTheWrongCounterPrevention(string name, bool perPoint)
    {
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            var abilities = new Seq<Majik.Core.Layers.AbilityDef>(face.Abilities.Select(ability =>
                ability is CounterDamagePreventionDef counter
                    ? perPoint ? counter with { PerPoint = false } : counter with { RequiresCounter = false }
                    : ability));
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, abilities, face.Spell)),
                definition.DefinitionKey);
        });

        await Assert.ThrowsAsync<Xunit.Sdk.EqualException>(() => perPoint
            ? ConjurantSpendsACounterForEachPoint()
            : ConditionalCounterPrevention(name));
    }

    private static async Task ConditionalCounterPrevention(string name)
    {
        using var game = WithDefinitions(2, name);
        var target = (Permanent)await game.EnterAsync(game.Alice, name);
        var dealer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 0, 4));
        var placesCountersOnEntry = name == "Oathsworn Knight";
        var count = placesCountersOnEntry ? 4 : 0;
        Assert.Equal(count, target.Counters.Count(CounterType.PlusOnePlusOne));
        if (!placesCountersOnEntry)
        {
            Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
            var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
            await game.ResolveAsync();
            Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
            count++;
            await game.EnterAsync(game.Bob, "Forest");
            await game.ResolveAsync();
            Assert.Equal(count, target.Counters.Count(CounterType.PlusOnePlusOne));
        }
        // CR 615.5: this prevention applies only while a +1/+1 counter remains.
        for (; count > 0; count--)
        {
            Assert.Equal(0, DamageFunnel.Deal(target, 2, dealer));
            Assert.Equal(count - 1, target.Counters.Count(CounterType.PlusOnePlusOne));
        }
        Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
    }

    private static async Task ConjurantSpendsACounterForEachPoint()
    {
        const string name = "Ugin's Conjurant";
        using var game = WithDefinitions(2, name);
        var target = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueX(4);
        game.AddMana(game.Alice, "4");
        Assert.True(await game.CastAsync(game.Alice, target));
        await game.ResolveAsync();
        Assert.Equal(4, target.Counters.Count(CounterType.PlusOnePlusOne));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 0, 5));
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), null);

        // War of the Spark release notes: if any counter remains it prevents the whole hit, even if counters run out.
        var together = await DamageFunnel.DealTogetherAsync([new(target, 1, first), new(target, 2, second)], context);
        Assert.All(together, result => Assert.Equal(0, result.Amount));
        Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, DamageFunnel.Deal(target, 3, first));
        Assert.Equal(0, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, DamageFunnel.Deal(target, 1, second));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 3)]
    public void AShieldCounterIsRemovedEvenWhenTheDamageCannotBePrevented(bool unpreventable, int marked)
    {
        // Call In a Professional ruling (2022-04-29); CR 122.1c, 615.12.
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        CountersService.Add(target, CounterType.Shield, 2);
        if (unpreventable) DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);

        Assert.Equal(marked, DamageFunnel.Deal(target, 3, source));
        Assert.Equal(marked, target.MarkedDamage);
        Assert.Equal(1, target.Counters.Count(CounterType.Shield));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoSourcesInOneEventRemoveOneShieldCounter(bool unpreventable)
    {
        // Streets of New Capenna release notes; CR 120.4, 122.1c, 615.12.
        using var game = WithDefinitions(4, "Disciplined Duelist");
        var target = (Permanent)await game.EnterAsync(game.Alice, "Disciplined Duelist");
        CountersService.Add(target, CounterType.Shield);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), null);
        var result = await DamageFunnel.DealTogetherAsync(
            [new(target, 1, first) { CantBePrevented = unpreventable },
             new(target, 2, second) { CantBePrevented = unpreventable }], context);

        Assert.Equal(new[] { unpreventable ? 1 : 0, unpreventable ? 2 : 0 }, result.Select(hit => hit.Amount));
        Assert.Equal(unpreventable ? 3 : 0, target.MarkedDamage);
        Assert.Equal(1, target.Counters.Count(CounterType.Shield));
        if (!unpreventable)
        {
            Assert.Equal(0, DamageFunnel.Deal(target, 1, first));
            Assert.Equal(1, DamageFunnel.Deal(target, 1, first));
        }
    }

    [Fact]
    public async Task AnEffectCanSpendAShieldButSacrificeStillMovesTheCreature()
    {
        // Streets of New Capenna release notes; CR 122.1c, 701.8b, 701.17a.
        using var game = WithDefinitions(4, "Disciplined Duelist");
        var target = (Permanent)await game.EnterAsync(game.Alice, "Disciplined Duelist");
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        await Cast(game, game.Alice, "Wrath of God", "2WW");
        await game.ResolveAsync();
        Assert.True(target.IsPresentOnBattlefield);
        Assert.Equal(0, target.Counters.Count(CounterType.Shield));

        CountersService.Add(target, CounterType.Shield);
        await Cast(game, game.Bob, "Diabolic Edict", "1B", game.Alice);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(0, target.Counters.Count(CounterType.Shield));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Phantom Nomad", 2, 2)]
    [InlineData("Phantom Nomad", 4, 2)]
    [InlineData("Phantom Tiger", 2, 2)]
    [InlineData("Phantom Tiger", 4, 2)]
    [InlineData("Phantom Flock", 2, 3)]
    [InlineData("Phantom Flock", 4, 3)]
    [InlineData("Phantom Wurm", 2, 4)]
    [InlineData("Phantom Wurm", 4, 4)]
    [InlineData("Phantom Centaur", 2, 3)]
    [InlineData("Phantom Centaur", 4, 3)]
    [InlineData("Phantom Nantuko", 2, 2)]
    [InlineData("Phantom Nantuko", 4, 2)]
    public async Task PhantomPreventionContinuesAfterTheLastCounter(string name, int seats, int entersWith)
    {
        // Phantom Nomad rulings (2004-10-04); CR 615.5 and 615.12.
        using var game = WithDefinitions(seats, name);
        var phantom = (Permanent)await game.EnterAsync(game.Alice, name);
        var foe = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        Assert.Equal(entersWith, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(phantom, 0, 4));
        if (name == "Phantom Nantuko")
        {
            phantom.ClearSummoningSickness();
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(phantom.EffectiveAbilities.OfType<ActivatedAbility>())));
            await game.ResolveAsync();
            Assert.True(phantom.IsTapped);
            Assert.Equal(++entersWith, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        }
        for (var counter = entersWith; counter > 0; counter--)
        {
            Assert.Equal(0, DamageFunnel.Deal(phantom, 2, foe));
            Assert.Equal(counter - 1, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        }
        Assert.Equal(0, DamageFunnel.Deal(phantom, 2, foe));
        CountersService.Add(phantom, CounterType.PlusOnePlusOne);
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        Assert.Equal(2, DamageFunnel.Deal(phantom, 2, foe));
        Assert.Equal(0, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, phantom.MarkedDamage);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Combust", 2, "1R", 5, false)]
    [InlineData("Combust", 4, "1R", 5, false)]
    [InlineData("Pinpoint Avalanche", 2, "3RR", 4, false)]
    [InlineData("Pinpoint Avalanche", 4, "3RR", 4, false)]
    [InlineData("Call In a Professional", 2, "2R", 3, true)]
    [InlineData("Call In a Professional", 4, "2R", 3, true)]
    public async Task TheActualSpellGetsThroughWithoutSpendingFinitePrevention(
        string name, int seats, string mana, int amount, bool wholeTurn)
    {
        // CR 615.7, 615.12. Call In a Professional removes one shield counter.
        using var game = WithDefinitions(seats, name);
        var target = (Permanent)game.Place(game.Alice, "Sun Titan");
        var opponent = game.Players[^1];
        var finite = new FiniteDamageShield(target, 3);
        game.Services.Replacements.Register(finite);
        CountersService.Add(target, CounterType.Shield, 2);
        await Cast(game, opponent, name, mana, target);
        await game.ResolveAsync();

        Assert.Equal(3, finite.RemainingPool);
        Assert.True(target.IsPresentOnBattlefield);
        Assert.Equal(amount, target.MarkedDamage);
        Assert.Equal(1, target.Counters.Count(CounterType.Shield));

        game.Alice.GainLife(2);
        Assert.Equal(wholeTurn ? 20 : 22, game.Alice.LifeTotal);
        var source = (Permanent)game.Place(opponent, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        CountersService.Add(second, CounterType.Shield);
        Assert.Equal(wholeTurn ? 2 : 0, DamageFunnel.Deal(second, 2, source));
        Assert.Equal(0, second.Counters.Count(CounterType.Shield));
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Disciplined Duelist", 2, false)]
    [InlineData("Disciplined Duelist", 4, false)]
    [InlineData("Swooping Protector", 2, true)]
    [InlineData("Swooping Protector", 4, true)]
    [InlineData("Rhox Pummeler", 2, false)]
    [InlineData("Rhox Pummeler", 4, false)]
    public async Task TheCounterEntersWithThePermanentAndCanBeSpent(string name, int seats, bool flash)
    {
        using var game = WithDefinitions(seats, name);
        var caster = game.Alice;
        var opponent = game.Players[^1];
        var target = flash ? (Permanent)await Cast(game, caster, name, "3W")
            : (Permanent)await game.EnterAsync(caster, name);
        await game.ResolveAsync();
        var dealer = (Permanent)game.Place(opponent, "Grizzly Bears");
        Assert.True(target.IsPresentOnBattlefield);
        Assert.Equal(1, target.Counters.Count(CounterType.Shield));
        var keyword = name == "Rhox Pummeler" ? "Trample" : flash ? "Flying" : "Double strike";
        Assert.True(Majik.Core.Combat.CombatAbilities.HasKeyword(target, keyword));

        // Streets of New Capenna notes; CR 122.1c, 122.6. Entry carries the shield to the damage event.
        Assert.Equal(0, DamageFunnel.Deal(target, 2, dealer));
        Assert.Equal(0, target.Counters.Count(CounterType.Shield));
        Assert.Equal(name != "Rhox Pummeler", Majik.Core.Combat.CombatAbilities.HasKeyword(target, keyword));
        Assert.Equal(2, DamageFunnel.Deal(target, 2, dealer));
        Assert.Equal(2, target.MarkedDamage);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Excruciator", 2)]
    [InlineData("Excruciator", 4)]
    [InlineData("Frenzied Baloth", 2)]
    [InlineData("Frenzied Baloth", 4)]
    public async Task StaticSuppressionTracksTheSourceAndTheKindOfDamage(string name, int seats)
    {
        using var game = WithDefinitions(seats, name);
        var own = name == "Excruciator";
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Players[^1], "Rumbling Baloth");
        var shield = new FiniteDamageShield(target, 5);
        game.Services.Replacements.Register(shield);

        // CR 611.3b, 615.12: the recipient is the same throughout.
        Assert.Equal(own ? 1 : 0, DamageFunnel.Deal(target, 1, source));
        Assert.Equal(own ? 0 : 1, DamageFunnel.Deal(target, 1, other, combat: true));
        ScenarioKit.Leave(game, source);
        Assert.Equal(0, DamageFunnel.Deal(target, 1, other, combat: true));
        Assert.Equal(3, shield.RemainingPool);
        Assert.Equal(1, target.MarkedDamage);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Leyline of Punishment", 2)]
    [InlineData("Leyline of Punishment", 4)]
    public async Task LeylineStopsPreventionAndLifeGainForEveryone(string name, int seats)
    {
        using var game = WithDefinitions(seats, name);
        var knight = (Permanent)game.Place(game.Bob, "Silver Knight");
        var shielded = (Permanent)game.Place(game.Alice, "Sun Titan");
        CountersService.Add(shielded, CounterType.Shield, 2);
        var red = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var lifelinker = (Permanent)game.Place(game.Bob, "Vampire Nighthawk");
        var leyline = (Permanent)await Cast(game, game.Alice, name, "2RR");
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();

        // CR 119.7, 615.12. It applies to every player, and the shield counter is still removed.
        Assert.Equal((1, 2), (DamageFunnel.Deal(knight, 1, red), DamageFunnel.Deal(shielded, 2, lifelinker)));
        Assert.Equal((1, 20), (shielded.Counters.Count(CounterType.Shield), game.Bob.LifeTotal));
        ScenarioKit.Leave(game, leyline);
        Assert.Equal((0, 0), (DamageFunnel.Deal(knight, 1, red), DamageFunnel.Deal(shielded, 2, lifelinker)));
        Assert.Equal(2, DamageFunnel.Deal(game.Alice, 2, lifelinker));
        Assert.Equal((0, 22), (shielded.Counters.Count(CounterType.Shield), game.Bob.LifeTotal));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Flaring Pain", 2)]
    [InlineData("Flaring Pain", 4)]
    public async Task FlaringPainStartsAtResolutionAndCanBeFlashedBack(string name, int seats)
    {
        using var game = WithDefinitions(seats, name);
        var target = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var dealer = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var shield = new FiniteDamageShield(target, 4);
        game.Services.Replacements.Register(shield);
        var spell = await Cast(game, game.Alice, name, "1R");
        Assert.Equal(0, DamageFunnel.Deal(target, 1, dealer));
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
        Assert.Equal(3, shield.RemainingPool);
        game.Services.Replacements.ExpireEndOfTurn();
        var nextShield = new FiniteDamageShield(target, 4);
        game.Services.Replacements.Register(nextShield);
        Assert.Equal(0, DamageFunnel.Deal(target, 1, dealer));
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{R}")))),
            string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(3, nextShield.RemainingPool);
    }

    [Fact]
    public async Task APhantomSpendsOneCounterInEachFightEvent()
    {
        using var game = WithDefinitions(4, "Phantom Wurm");
        var phantom = (Permanent)await game.EnterAsync(game.Alice, "Phantom Wurm");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), null);

        // CR 701.14c: the two directions of a self-fight are one damage packet.
        Fx.Fight(phantom, phantom);
        Assert.Equal(3, phantom.Counters.Count(CounterType.PlusOnePlusOne));

        // CR 120.4b: both incoming hits of these simultaneous fights use the same event.
        await Fx.FightTogetherAsync([new(new(phantom), new(bears)), new(new(phantom), new(giant))], context);
        Assert.Equal(2, phantom.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, phantom.MarkedDamage);
        Assert.Equal(5, bears.MarkedDamage);
        Assert.Equal(5, giant.MarkedDamage);
    }

    [Fact]
    public async Task TwoBlockersSpendOnePhantomCounterInTheSameCombatStep()
    {
        using var game = WithDefinitions(4, "Phantom Wurm");
        var attacker = (Permanent)await game.EnterAsync(game.Alice, "Phantom Wurm");
        var first = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan(
            [new BlockerDeclaration(first, attacker), new BlockerDeclaration(second, attacker)]));
        var spent = game.Record<CountersRemovedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.True(attacker.IsPresentOnBattlefield);
        Assert.Equal(0, attacker.MarkedDamage);
        Assert.Equal(3, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, Assert.Single(spent, entry => entry.Target == attacker).Amount);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task EachCombatDamageStepConsumesADifferentShield(int shields, int incoming)
    {
        using var game = WithDefinitions(2);
        var attacker = (Permanent)game.Place(game.Alice, "Fencing Ace");
        var blocker = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        CountersService.Add(blocker, CounterType.Shield, shields);
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        var hits = game.Record<CombatDamageDealtEvent>();
        var spent = game.Record<CountersRemovedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(incoming, hits.Where(hit => hit.TargetCard == blocker).Sum(hit => hit.Amount));
        Assert.Equal(shields, spent.Count(entry => entry.Target == blocker));
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    [Fact]
    public void AShieldedFightUsesOneDamageEvent()
    {
        using var game = WithDefinitions(2);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        foreach (var fighter in new[] { first, second }) CountersService.Add(fighter, CounterType.Shield);
        var spent = game.Record<CountersRemovedEvent>();

        Fx.Fight(first, second);

        Assert.Equal(2, spent.Count);
        Assert.Single(spent, hit => hit.Target == first);
        Assert.Single(spent, hit => hit.Target == second);
        Assert.All(new[] { first, second }, fighter =>
        {
            Assert.Equal(0, fighter.Counters.Count(CounterType.Shield));
            Assert.Equal(0, fighter.MarkedDamage);
        });
    }

    [Fact]
    public async Task EachPermanentAsksItsControllerInApnapOrderBeforeEitherShieldIsSpent()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Hill Giant");
        foreach (var target in new[] { first, second })
        {
            CountersService.Add(target, CounterType.Shield);
            target.AddRegenerationShield();
        }
        var questions = new List<Player>();
        game.SetTurn(game.Bob);
        game.SetAgent(game.Alice, new ReplacementOrderRecorder(game.Alice, questions, first, second));
        game.SetAgent(game.Carol, new ReplacementOrderRecorder(game.Carol, questions, first, second));
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), null);

        await OracleSpellBinder.MoveToGraveyardAsync([first, second], ZoneMoveReason.Destroy, context);

        Assert.Equal([game.Carol, game.Alice], questions);
        Assert.All(new[] { first, second }, target =>
        {
            Assert.True(target.IsPresentOnBattlefield);
            Assert.Equal(0, target.Counters.Count(CounterType.Shield));
            Assert.Equal(1, target.RegenerationShieldCount);
        });
    }

    private sealed class ReplacementOrderRecorder(Player seat, List<Player> questions, Permanent first, Permanent second)
        : StubAgent, IPlayerAgent
    {
        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct)
        {
            questions.Add(seat);
            Assert.All(new[] { first, second }, target => Assert.Equal(1, target.Counters.Count(CounterType.Shield)));
            var shield = Assert.Single(orders, option => option.Contains("a shield counter is removed", StringComparison.Ordinal));
            return Task.FromResult(Array.IndexOf(orders.ToArray(), shield));
        }
    }

    [Theory]
    [InlineData("Day of Judgment", 0)]
    [InlineData("Day of Judgment", 1)]
    [InlineData("Wrath of God", 0)]
    public async Task AShieldCompetesWithRegenerationAndProtectsTheRestOfTheSweep(string sweeper, int order)
    {
        using var game = WithDefinitions(4);
        var contestant = (Permanent)game.Place(game.Bob, "River Boa");
        var another = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var indestructible = (Permanent)game.Place(game.Alice, "Hazoret the Fervent");
        foreach (var target in new[] { contestant, another, indestructible })
            CountersService.Add(target, CounterType.Shield, 2);
        contestant.AddRegenerationShield();
        game.Script(game.Bob).QueueReplacementOrder(order);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        await Cast(game, game.Alice, sweeper, "2WW");
        await game.ResolveAsync();

        Assert.All(new[] { contestant, another, indestructible }, card => Assert.True(card.IsPresentOnBattlefield));
        Assert.Equal(1, another.Counters.Count(CounterType.Shield));
        Assert.Equal(2, indestructible.Counters.Count(CounterType.Shield));
        var asked = game.Script(game.Bob).ReplacementOrdersAsked;
        var regenerates = sweeper == "Day of Judgment"
            && Assert.Single(asked)[order].Contains("regenerated", StringComparison.Ordinal);
        if (sweeper == "Wrath of God") Assert.Empty(asked);
        Assert.Equal(regenerates ? 2 : 1, contestant.Counters.Count(CounterType.Shield));
        Assert.Equal(regenerates ? 0 : 1, contestant.RegenerationShieldCount);
        Assert.Equal(regenerates, contestant.IsTapped);
    }

    [Theory]
    [InlineData("lethal")]
    [InlineData("deathtouch")]
    [InlineData("zero toughness")]
    public async Task AShieldDoesNotReplaceStateBasedDeath(string reason)
    {
        using var game = WithDefinitions(2);
        var victim = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var foe = game.Bob;
        var source = (Permanent)game.Place(foe, "Vampire Nighthawk");
        var spent = game.Record<CountersRemovedEvent>();
        CountersService.Add(victim, CounterType.Shield, 2);
        if (reason == "zero toughness") game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(victim, 0, -2));
        else if (reason == "lethal")
        {
            // A shield placed on an already marked creature cannot replace lethal damage.
            CountersService.Remove(victim, CounterType.Shield, 2);
            DamageFunnel.Deal(victim, 2, foe);
            CountersService.Add(victim, CounterType.Shield, 2);
            spent.Clear();
        }
        else
        {
            DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
            Assert.Equal(1, DamageFunnel.Deal(victim, 1, source));
        }

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        if (reason == "deathtouch") Assert.Equal(1, Assert.Single(spent).Amount);
        else Assert.Empty(spent);
    }

    private static async Task<Card> Cast(TestGame game, Majik.Core.Players.Player player, string name, string mana,
        params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, spell, targets),
            $"{name}: {string.Join("; ", game.Script(player).ActionsReversed)}");
        return spell;
    }

    private static TestGame WithDefinitions(int seats, params string[] names)
    {
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var name in names)
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            var generated = DefinitionGenerator.GenerateReplacing(card);
            Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
            definitions.Add(name, generated.Card!.Definition);
        }
        seats = Math.Max(seats, Table.MinimumSeats);
        Table.Count();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, definitions: definitions);
    }
}

internal sealed class UnpreventableHitSpellGame : BoardSpellGame
{
    internal const string Partition = "unpreventable-hit";
    internal override string Row => Partition;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "Fixture deals 4 damage to target creature. The damage can't be prevented";
    internal override IEnumerable<string> OtherWords => ["Fixture deals 4 damage to target creature. That creature can't block"];
    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = (Permanent)game.Place(foe, "Ghalta and Mavren");
        var shield = new FiniteDamageShield(target, 6);
        game.Services.Replacements.Register(shield);
        var damage = words.Contains("5 damage", StringComparison.Ordinal) ? 5 : 4;
        return new(() => $"{target.MarkedDamage}/{shield.RemainingPool}", $"{damage * casters.Count}/6") { Chosen = [target] };
    }

    internal override Task PlayCard(string name, Variant variant, int seats = 2) =>
        new DamageHInAGameTests().TheActualSpellGetsThroughWithoutSpendingFinitePrevention(
            name, seats, name == "Combust" ? "1R" : "3RR", name == "Combust" ? 5 : 4, false);
}

internal sealed class TurnDamageProhibitionSpellGame : BoardSpellGame
{
    internal const string Partition = "turn-prohibition";
    internal override string Row => Partition;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "damage can't be prevented this turn";
    internal override IEnumerable<string> OtherWords => ["combat damage can't be prevented this turn"];
    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var dealer = (Permanent)game.Place(casters[0], "Grizzly Bears");
        var target = (Permanent)game.Place(foe, "Rumbling Baloth");
        game.Services.Replacements.Register(new FiniteDamageShield(target, 3));
        var dealt = 0;
        return new(() => dealt.ToString(), "2") { Then = () =>
        {
            dealt = DamageFunnel.Deal(target, 2, dealer);
            return Task.CompletedTask;
        } };
    }

    internal override Task PlayCard(string name, Variant variant, int seats = 2) =>
        new DamageHInAGameTests().FlaringPainStartsAtResolutionAndCanBeFlashedBack(name, seats);
}

[Trait("Category", "Guard")]
public sealed class DamageHSpellRowProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Hit = UnpreventableHitSpellGame.Partition;
    private const string Turn = TurnDamageProhibitionSpellGame.Partition;

    private static BoardSpellGame Game(string row) => (BoardSpellGame)SpellRowGame.For(row);
    private static string Card(string row) => row == Hit ? "Pinpoint Avalanche" : "Flaring Pain";

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Hit), ProvesFamily(Family, Scenario.Baseline, Partition = Turn)]
    public Task Baseline(string row) => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{row};{Game(row).Words}", row == Hit ? "Fixture" : null));

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Hit), ProvesFamily(Family, Scenario.ControlChange, Partition = Turn)]
    public Task OtherController(string row) => Game(row).Play(Card(row), Variant.ControlChange, 2);

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Hit), ProvesFamily(Family, Scenario.ThreeSeats, Partition = Turn)]
    public Task FourSeats(string row) => Game(row).Play(Card(row), Variant.ThreeSeats, 4);

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Hit), ProvesFamily(Family, Scenario.Copy, Partition = Turn)]
    public Task Copied(string row) => Game(row).Play(Card(row), Variant.Copy, 2);

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Hit), ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Turn)]
    public Task CounteredAndRecast(string row) => Game(row).CounteredThenCastAgain(Card(row), Variant.Plain);

    [Theory, InlineData(Hit), InlineData(Turn)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Hit), ProvesFamily(Family, Scenario.Replacement, Partition = Turn)]
    public Task ExiledAfterResolution(string row) => Game(row).Play(Card(row), Variant.Plain, 2, restInPeace: true);
}
