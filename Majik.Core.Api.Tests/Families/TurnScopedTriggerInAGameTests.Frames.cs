using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The registration with frames of other shapes than the released one: what later cards put into it.</summary>
public sealed partial class TurnScopedTriggerInAGameTests
{
    private static readonly TriggerDef.SpellCast YouCastACreature =
        new(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));

    private static CardDefinition Watcher(TriggeredAbilityDef frame) =>
        CardDefinition.Instant("Fixture watcher", "{0}").Spell(_ => { }, new EffectDef.RepeatThisTurn(frame)).Build();

    private static Permanent ActivatedWatcher(TestGame game, TriggeredAbilityDef frame) =>
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture source", "", 1, 1)
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{0}")), default,
                new EffectDef.RepeatThisTurn(frame), TimingDef.AnyTime)).Build(), game.Alice));

    // CR 603.7d, 800.4a: the watcher is its controller's, whoever owns the card it came from.
    [Fact]
    public async Task TheOwnerOfTheCopiedCardLeavingKeepsAnotherPlayersRegistration()
    {
        using var game = Table(4);
        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, "Glimpse of Nature", "G");
        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(game.Alice.HasLost);
        game.SetTurn(game.Bob);

        var library = game.Bob.Zones.Library.Count;
        await ScenarioKit.Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.Equal(library - 1, game.Bob.Zones.Library.Count);
    }

    // CR 603.2c, 603.10a: each of the creatures that die together counts, and each firing runs both instructions.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimultaneousDeathsEachRunBothInstructions(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var frame = new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(1)), new EffectDef.GainLife(QuantityDef.Of(3)))));
        ScenarioKit.Leave(game, game.Place(you, "Grizzly Bears"));
        var setup = game.Place(you, DefinitionBuild.Build(Watcher(frame), you), ZoneType.Hand);
        Assert.True(await game.CastAsync(you, setup));
        await game.ResolveAsync();
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Players[^1], "Hill Giant");
        var (library, life) = (you.Zones.Library.Count, you.LifeTotal);

        await ScenarioKit.Cast(game, you, "Wrath of God", "2WW");
        var fork = Fork(game);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal((library - 3, life + 9), (fork.Game.Players[0].Zones.Library.Count, fork.Game.Players[0].LifeTotal));
        Assert.Equal((library, life), (you.Zones.Library.Count, you.LifeTotal));

        await game.ResolveAsync();
        Assert.Equal((library - 3, life + 9), (you.Zones.Library.Count, you.LifeTotal));
    }

    // CR 603.3d, 603.7e: targets are chosen for each firing, and "you" stays the player who controlled the
    // activation after its source has changed controllers.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetedFiringBelongsToTheActivatorAfterTheSourceChangesControllers(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = ActivatedWatcher(game, new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
            new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(2)), Seq.Of(TargetSpec.Opponent())));
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);

        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        Assert.Empty(fired);

        await game.EnterAsync(you, "Grizzly Bears");
        var victim = game.Players[^1];
        game.Script(you).QueueTargets([victim]);
        await CounterAbilityGame.PutPending(game, you);
        var entry = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries().OfType<StackEntry>()
            .Single(e => e.Object is RepeatingDelayedTriggeredAbility));
        Assert.Same(you, entry.Object.Controller);
        using (game.Game.EnterScope())
            OntoTheStack.CopyDelayed(game.Services.Stack, entry, you, game.Services.EventBus);

        var fork = Fork(game);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(16, fork.Game.Players[^1].LifeTotal);
        Assert.Equal(20, victim.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(16, victim.LifeTotal);
    }

    // CR 603.5: the controller answers for each firing as it resolves, in a copy of the game too.
    [Fact]
    public async Task AnOptionalFiringAsksOnEachResolution()
    {
        using var game = Table(2);
        var you = game.Alice;
        var frame = new TriggeredAbilityDef(YouCastACreature, new EffectDef.Draw(QuantityDef.Of(1))) { Optional = true };
        var setup = game.Place(you, DefinitionBuild.Build(Watcher(frame), you), ZoneType.Hand);
        Assert.True(await game.CastAsync(you, setup));
        await game.ResolveAsync();
        var library = you.Zones.Library.Count;

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await CounterAbilityGame.PutPending(game, you);
        Fork(game);
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Equal(library, you.Zones.Library.Count);

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(library - 1, you.Zones.Library.Count);
    }

    // CR 603.7a: a copy of the game whose moments were counted anew still knows what came before the registration.
    [Fact]
    public async Task ARenamedCopyOfTheGameKeepsTheMomentOfTheRegistration()
    {
        using var game = Table(2);
        var you = game.Alice;
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        await ScenarioKit.Cast(game, you, "Glimpse of Nature", "G");
        await game.ResolveAsync();
        var (copy, state) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(state.IsComplete);
        var mine = state.CardMap[bears.InstanceId];
        SeatCanonicalForm.Apply(copy);
        var player = state.Players[0];
        var library = player.Zones.Library.Count;
        var driver = copy.Drive(state.Players.ToDictionary(seat => seat, IPlayerAgent (_) => new ScriptedAgent { PlainAnswers = true }),
            new GameRandom(104));
        using (driver.Open())
        {
            driver.SetPosition(player, 1, StateMachine.StepStateType.PreCombatMain);
            Assert.True(await driver.ActAsync(player, new PriorityAction.CastSpell(mine, [])));
            await driver.PriorityRoundAsync();
        }
        Assert.Equal(library - 1, player.Zones.Library.Count);
    }

    // CR 701.27g: the source transforms unless it has transformed since the delayed ability was created, whatever
    // it did between the activation and its resolution.
    [Fact]
    public async Task ASelfTransformCountsFromTheRegistration()
    {
        using var game = Table(2);
        var you = game.Alice;
        var watch = new EffectDef.RepeatThisTurn(new TriggeredAbilityDef(YouCastACreature, new EffectDef.TransformSelf()));
        var front = CardDefinition.Creature("Fixture Front", "{1}", 1, 1)
            .Activated(c => c.Mana("{1}"), _ => { }, new EffectDef.TransformSelf())
            .Activated(c => c.Mana("{2}"), _ => { }, watch).Build().Faces[0];
        var back = CardDefinition.Creature("Fixture Back", "", 3, 3).Build().Faces[0];
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(
            new CardDefinition("Fixture Front // Fixture Back", Layout.Transform, Seq.Of(front, back)), you));
        var abilities = source.Abilities.OfType<IActivatedAbility>().ToArray();
        game.AddMana(you, "CCC");
        Assert.True(await game.ActivateAsync(you, abilities[1]));
        Assert.True(await game.ActivateAsync(you, abilities[0]));
        await game.ResolveAsync();
        Assert.True(source.MdfcState!.IsBackFace);

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.False(source.MdfcState.IsBackFace);

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.False(source.MdfcState.IsBackFace);
    }
}
