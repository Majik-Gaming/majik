using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Activating;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

public sealed class PermanentBanInAGameTests
{
    [Fact]
    public void ADetainedPermanentCannotUseManaOrOrdinaryAbilities()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var mana = Assert.Single(elves.Abilities.OfType<IManaAbility>());
        var ability = new ActivatedAbility(elves, game.Bob);
        elves.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, game.Bob);
        var validator = new ActionValidator();
        Assert.True(mana.CanActivate());
        Assert.True(validator.ValidateAction(action).IsValid);

        // The three effects of detain (CR 701.35a), until Alice's next turn.
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, elves, game.Alice));
        effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotBlock, elves, game.Alice));
        effects.Register(RuleEffects.CantActivate(elves, excludesManaAbilities: false).UntilNextTurnOf(game.Alice));

        Assert.Equal((false, false), (mana.CanActivate(), validator.ValidateAction(action).IsValid));
        Assert.Equal(ManaAffordability.Impossible,
            new ManaAvailability(PaymentContext.For(game.Bob)).CanPayWithAnySource(ManaCost.Parse("{G}"), ManaSpendContext.None));

        var fork = GameStateCloner.Clone(game.Players);
        var forked = (Permanent)fork.CardMap[elves.InstanceId];
        using (fork.PlayerFor(game.Bob).Game!.EnterScope())
            Assert.False(Assert.Single(forked.Abilities.OfType<IManaAbility>()).CanActivate());

        elves.ChangeController(game.Alice);
        Assert.True(effects.HasActivationRestriction(elves));
        game.Leave(elves, ZoneType.Exile);
        game.Services.Zones.MoveCard(elves, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.False(effects.HasActivationRestriction(elves));
    }

    [Fact]
    public async Task AThisTurnBanOverlapsDetainAndExpiresAtCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        using var scope = game.Game.EnterScope();
        var first = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var second = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        var firstMana = Assert.Single(first.Abilities.OfType<IManaAbility>());
        var secondMana = Assert.Single(second.Abilities.OfType<IManaAbility>());
        game.SetTurn(game.Bob, turn: 1);
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantActivate(first, excludesManaAbilities: false, untilEndOfTurn: true));
        effects.Register(RuleEffects.CantActivate(second, excludesManaAbilities: false, untilEndOfTurn: true));
        effects.Register(RuleEffects.CantActivate(second, excludesManaAbilities: false).UntilNextTurnOf(game.Alice));

        Assert.False(firstMana.CanActivate());
        Assert.False(secondMana.CanActivate());
        await game.RunTurnAsync(game.Bob, turn: 1);
        Assert.True(firstMana.CanActivate());
        Assert.False(secondMana.CanActivate());
        await game.RunTurnAsync(game.Alice, turn: 2);
        Assert.True(secondMana.CanActivate());
    }

    [Theory]
    [InlineData("Bonesplitter")]
    [InlineData("Smuggler's Copter")]
    [InlineData("Jace Beleren")]
    public async Task AnAuraRefusesActivationsUntilItLeaves(string name)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        var target = (Permanent)game.Place(game.Bob, name);
        var creature = (Permanent)game.Place(game.Bob, "Hill Giant");
        var aura = game.Place(game.Alice, "Planar Disruption", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        Assert.True(await game.CastAsync(game.Alice, aura, target));
        await game.ResolveAsync();

        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "1");
        var ordinary = target.Abilities.OfType<ActivatedAbility>().SingleOrDefault();
        var loyalty = target.Abilities.OfType<LoyaltyAbility>().FirstOrDefault(ability => ability.LoyaltyChange > 0);
        Assert.True(ordinary is not null || loyalty is not null);
        Assert.NotNull(Refusal());
        Assert.False(await Activate());

        game.Leave(aura, ZoneType.Graveyard);
        Assert.Null(Refusal());
        Assert.True(await Activate());

        ActivationRefusal? Refusal() => (ordinary is null ? Activatable.Of(loyalty!) : Activatable.Of(ordinary))
            .WhyNot(game.Bob, game.Context(game.Bob));
        Task<bool> Activate() => ordinary is null
            ? game.ActAsync(game.Bob, new PriorityAction.ActivateLoyaltyAbility(loyalty!, []))
            : name == "Bonesplitter"
                ? game.ActivateAsync(game.Bob, ordinary, creature)
                : game.ActivateAsync(game.Bob, ordinary);
    }

    [Fact]
    public void BotsRateABanByWhatItStopsAndWhenItEnds()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var target = new Affected.Target(0);
        EffectDef.PermanentBan Ban(DurationDef duration, params RuleChange[] rules) => new(target, Seq.Of(rules), duration);
        EffectDef.Instructions Joined(EffectDef first, EffectDef.PermanentBan ban) => new(Seq.Of(first, ban))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence),
            Subjects = Seq.Of(EffectDef.StepSubject.Usual, EffectDef.StepSubject.It),
        };
        int Worth(EffectDef.Instructions joined, Player active, StepStateType step)
        {
            game.SetTurn(active, step);
            return BoundStepWorth.For(joined, game.Context(game.Alice), elves, source: false);
        }

        var tap = new EffectDef.Tap(target);
        var untap = new EffectDef.Untap(target);
        var locked = new RuleChange.CantActivate(false);
        var brief = DurationDef.UntilEndOfTurn;
        // Over at cleanup: worth something only before an attack that it stops, by tapping or by its own words.
        Assert.True(Worth(Joined(tap, Ban(brief, locked)), game.Bob, StepStateType.BeginningOfCombat) > 0);
        Assert.True(Worth(Joined(untap, Ban(brief, new RuleChange.CantAttack(), locked)), game.Bob, StepStateType.BeginningOfCombat) > 0);
        Assert.Equal(0, Worth(Joined(untap, Ban(brief, locked)), game.Bob, StepStateType.BeginningOfCombat));
        Assert.Equal(0, Worth(Joined(tap, Ban(brief, locked)), game.Alice, StepStateType.PreCombatMain));
        // Until the bot's next turn: worth the mana, the attack and the block it takes, at any time.
        var next = Worth(Joined(tap, Ban(DurationDef.UntilYourNextTurn, new RuleChange.CantAttack(), new RuleChange.CantBlock(), locked)),
            game.Alice, StepStateType.PreCombatMain);
        var manaOnly = Worth(Joined(tap, Ban(DurationDef.UntilYourNextTurn, locked)), game.Alice, StepStateType.PreCombatMain);
        Assert.True(next > manaOnly && manaOnly > 0, $"{next} for the whole ban, {manaOnly} for the activations.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void ActivationQueriesAllocateNothingAndVisitOnlyActivationRules(int bans)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var effects = game.Services.Effects;
        var otherVisits = 0;
        var banVisits = 0;
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, _ => { otherVisits++; return true; }));
        Assert.True(effects.HasRestriction(forest, CombatRestriction.CannotAttack));
        var target = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var definition = RuleEffects.CantActivate(target, excludesManaAbilities: false).Def;
        for (var i = 0; i < bans; i++)
            effects.Register(new DefinedEffect(definition, Layer.Rules, target)
            {
                Rule = new RuleBinding(candidate =>
                {
                    banVisits++;
                    return ReferenceEquals(candidate, target);
                }),
            });

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++)
                if (effects.HasActivationRestriction(forest, isManaAbility: true))
                    throw new InvalidOperationException("An unrestricted Forest cannot be banned.");
        }, () => (otherVisits, banVisits) = (0, 0)).AtMost(0);
        Assert.Equal(0, otherVisits);
        Assert.Equal(100 * bans, banVisits);
    }
}
