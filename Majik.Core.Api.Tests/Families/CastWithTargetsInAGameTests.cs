using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastWithTargetsInAGameTests
{
    internal const string Head = "Whenever you cast a spell with one or more targets";
    internal const string Draw = "draw that many cards";
    internal const string Bibliophile = "Voracious Bibliophile";

    // CR 115.3, 115.9a, 601.2i, 603.2c: two clauses count separately, even if the spell is countered.
    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(2)]
    [SecondEffectCase]
    public async Task CountsBothOccurrencesOfTheSamePlayerAfterTheSpellIsCountered(int seats)
    {
        using var game = Table(seats);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var source = game.Place(caster, Bibliophile);
        var draws = game.Record<CardDrawnEvent>();

        var spell = await CastTwoOccurrences(game, caster, game.Alice);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(caster);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(source, firing.Source);
        Assert.Equal(2, firing.TriggeringAmount);
        Assert.Null(firing.TriggeringSpellManaValue);
        Assert.Equal(new object[] { game.Alice, game.Alice }, spell.ChosenTargets);

        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        Assert.True(await game.CastAsync(game.Alice, counter, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(2, draws.Count);
        Assert.All(draws, draw => Assert.Same(caster, draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task RetargetingAndTheftLeaveTheWaitingDrawWithItsOriginalController(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Bibliophile);
        var draws = game.Record<CardDrawnEvent>();
        var spell = await CastTwoOccurrences(game, game.Alice, game.Bob);

        using (game.Game.EnterScope())
        {
            var newTarget = seats == 2 ? game.Alice : game.Players[^1];
            Assert.True(new TargetChange(spell, game.Context(game.Alice)).TryApply([null, newTarget]));
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        }
        await game.ResolveAsync();

        Assert.Same(game.Bob, source.Controller);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(18, (seats == 2 ? game.Alice : game.Players[^1]).LifeTotal);
        Assert.Equal(2, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
        await game.ResolveAsync();
        Assert.Same(game.Bob, draws.Last().Player);

        // CR 702.9, 702.20: the stolen dragon stays untapped and flies over a ground blocker.
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        source.ClearSummoningSickness();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Alice)]));
        var life = game.Alice.LifeTotal;
        await game.RunTurnAsync(game.Bob);
        var blocks = Assert.Single(decisions.Entries.Select(entry => entry.Decision).OfType<DeclareBlockers>(),
            request => request.For == game.Alice);
        Assert.NotNull(blocks.Request.Check(new BlockPlan([new(blocker, source)])));
        Assert.False(source.IsTapped);
        Assert.Equal(life - 3, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task UpToCountsOnlyChosenTargets(int chosen)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Bibliophile);
        var effect = new EffectDef.DealDamage(new Affected.Target(0, Distributive: true), QuantityDef.Of(3));
        var card = Hold(game, CardDefinition.Instant("Fixture Optional Targets", "{R}")
            .Spell(slots => slots.Target(TargetSpec.Player().UpTo(2)), effect));
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueTargets(chosen == 0 ? [] : [game.Bob]);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, card));
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        var question = new ChooseTargets(game.Alice, new DecisionContext(DecisionReason.Targets, request.Description), request);
        Assert.False(question.Check([game.Bob, game.Bob]).IsLegal);
        Assert.Equal(chosen, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(chosen, draws.Count);
        Assert.Equal(20 - 3 * chosen, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CountsTargetsOfChosenModesAndCountsARecipientOnceWhenDamageIsDivided(int chosen)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Bibliophile);
        var effect = new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(1));
        var targets = Seq.Of(TargetSpec.Player());
        var modal = new EffectDef.Modal(1, 2, Seq.Of(new ModeDef("One.", targets, effect), new ModeDef("Two.", targets, effect)));
        var card = Hold(game, CardDefinition.Instant("Fixture Several Modes", "{R}").WithSpell(new SpellDef(default, modal)).Build());
        game.Script(game.Alice).QueueModes(chosen == 1 ? [0] : [0, 1]);
        game.AddMana(game.Alice, "R");
        var draws = game.Record<CardDrawnEvent>();
        Assert.True(await game.CastAsync(game.Alice, card, Enumerable.Repeat<object>(game.Bob, chosen).ToArray()));
        await game.ResolveAsync();
        Assert.Equal(chosen, draws.Count);
        Assert.Equal(20 - chosen, game.Bob.LifeTotal);

        var arc = game.Place(game.Alice, "Arc Lightning", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        game.Script(game.Alice).QueueDamageDivision(3);
        Assert.True(await game.CastAsync(game.Alice, arc, game.Bob));
        await game.ResolveAsync();
        Assert.Equal(chosen + 1, draws.Count);
        Assert.Equal(17 - chosen, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AnOpponentExcludesATeammateAndAnyPlayerIncludesTheController()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1));
        game.SetTurn(game.Alice);
        var opponent = Listener(game, "Whenever an opponent casts a spell with one or more targets");
        var player = Listener(game, "Whenever a player casts a spell with one or more targets");
        foreach (var caster in game.Players.Take(3))
            await ScenarioKit.Cast(game, caster, "Shock", "R", game.Players[3]);
        var fired = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Concat(game.Services.Stack.GetAll().OfType<TriggeredAbility>()).ToArray();
        Assert.Same(game.Carol, Assert.Single(fired, trigger => trigger.Source == opponent).TriggeringPlayer);
        Assert.Equal(3, fired.Count(trigger => trigger.Source == player));
        await game.ResolveAsync();
        Assert.Equal(4, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopyingTheSpellDoesNotFireButCopyingTheTriggerKeepsItsCount(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Bibliophile);
        var spell = await CastTwoOccurrences(game, game.Alice, game.Bob);
        using (game.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
            Assert.Equal(1, game.Services.Triggers.PendingCount);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var entry = game.Services.Stack.TargetableEntries().OfType<StackEntry>()
                .Single(entry => entry.Object is TriggeredAbility);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
            Assert.Equal(2, copy.TriggeringAmount);
        }
        await game.ResolveAsync();
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
        Assert.Equal(2, game.Bob.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceBlinkKeepsTheFiringButCounteringTheAbilityStopsIt(bool counter)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Bibliophile);
        var incarnation = source.Ref;
        await CastTwoOccurrences(game, game.Alice, game.Bob);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (counter)
        {
            using var scope = game.Game.EnterScope();
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, firing));
        }
        else
        {
            await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", source);
        }
        await game.ResolveAsync();
        Assert.Equal(counter ? 0 : 2, game.Alice.Zones.Hand.Count);
        Assert.Equal(17, game.Bob.LifeTotal);
        if (!counter) Assert.NotEqual(incarnation, source.Ref);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWatcherDoesNotMakeTheBotAimItsDamageAtItself(bool watcher)
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        if (watcher) game.Place(game.Alice, Bibliophile);
        var damage = new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(3));
        var card = Hold(game, CardDefinition.Instant("Fixture Player Damage", "{R}")
            .Spell(slots => slots.Target(TargetSpec.Player()), damage));
        var bot = BotSeat.Create(game.Alice, "boros-energy", seed: 1);
        game.Script(game.Alice).OtherTargets = request => bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal((20, 17), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(watcher ? 1 : 0, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task ACopyCastDuringAnAttackTriggersButTheAttackAbilityDoesNot()
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, Bibliophile);
        var lich = (Creature)game.Place(game.Alice, "Demilich");
        lich.ClearSummoningSickness();
        var shock = game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mountain");
        var cast = game.Script(game.Alice);
        cast.QueueAttackers(new CombatPlan([new AttackerDeclaration(lich, game.Bob)]));
        cast.QueueTargets([shock]);
        cast.QueueYesNo(true);
        cast.QueueTargets([game.Bob]);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        await game.RunTurnAsync(game.Alice);
        var fired = Assert.IsType<TriggeredAbility>(Assert.Single(firings, e => e.Ability.Source == source).Ability);
        Assert.Equal(1, fired.TriggeringAmount);
        Assert.Equal(14, game.Bob.LifeTotal);
        var sorcerer = (Creature)game.Place(game.Alice, "Prodigal Sorcerer");
        sorcerer.ClearSummoningSickness();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(sorcerer.Abilities.OfType<IActivatedAbility>()), game.Bob));
        await game.ResolveAsync();
        Assert.Equal(13, game.Bob.LifeTotal);
        Assert.Single(firings, e => e.Ability.Source == source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksRetainTheCountAfterTheSourceAndTargetLeave(bool stacked)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, Bibliophile);
        await CastTwoOccurrences(game, game.Alice, game.Players[^1]);
        using (game.Game.EnterScope())
        {
            if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            game.Leave(source, ZoneType.Exile);
            game.Game.Leave(game.Players[^1], LeaveReason.Conceded);
        }
        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            var top = stacked ? copy.Game.Services.Stack.Top : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed);
            Assert.Equal(2, Assert.IsType<TriggeredAbility>(top).TriggeringAmount);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(2, copy.Game.Players[0].Zones.Hand.Count);
            Assert.Empty(game.Alice.Zones.Hand.GetCards());
        }
        await game.ResolveAsync();
        Assert.Equal(2, game.Alice.Zones.Hand.Count);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState, from.Services.Cards);
    }

    private static ICard Listener(TestGame game, string head) => game.Place(game.Alice, DefinitionBuild.Build(
        CardDefinition.Creature("Fixture Reader", "", 3, 3).WithAbility(TriggerProductGame.Frame(head, Draw)).Build(), game.Alice));

    private static ICard Hold(TestGame game, CardDefinition definition) =>
        game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);

    internal static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(alice: seat, bob: seat, carol: seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    internal static async Task<Spell> CastTwoOccurrences(TestGame game, Player caster, Player target)
    {
        var damage = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(1)),
            new EffectDef.DealDamage(new Affected.Target(1), new QuantityDef.Fixed(2))));
        var definition = CardDefinition.Instant("Fixture Two Clauses", "{R}")
            .Spell(slots => slots.Target(TargetSpec.Player()).Target(TargetSpec.Player()), damage);
        var card = (Card)game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, card, target, target));
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }
}
