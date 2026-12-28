using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastAtTargetsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellThatTargetsTheSourceTwiceTriggersOnceAboveTheSpell(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        game.SetTurn(game.Alice);
        var definition = CardDefinition.Creature("Fixture Hero", "", 2, 4)
            .WithAbility(TriggerProductGame.Frame("Whenever you cast a spell that targets this creature", "you gain 1 life"));
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        var effect = new EffectDef.GainLife(QuantityDef.Of(0));
        var trick = CardDefinition.Instant("Fixture Two Clauses", "{G}")
            .Spell(slots => { slots.Target(TargetSpec.Creature()); slots.Target(TargetSpec.Creature()); }, effect);
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(trick.Build(), game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "G");

        Assert.True(await game.CastAsync(game.Alice, card, source, source));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
        Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());

        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    private const string Heroic = "Whenever you cast a spell that targets this creature";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyCountsDistinctTargets(bool another)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hero = Listener(game, Heroic.Replace("targets", "targets only", StringComparison.Ordinal), "you gain 1 life");
        var other = TriggerEventGame.Creature(game, game.Alice);

        await CastAt(game, game.Alice, hero, another ? other : hero);
        await game.ResolveAsync();

        Assert.Equal(another ? 20 : 21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task CopyingAndChangingTargetsDoNotFireHeroic()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hero = Listener(game, Heroic, "you gain 1 life");
        var other = TriggerEventGame.Creature(game, game.Alice);

        var first = await CastAt(game, game.Alice, other);
        using (game.Game.EnterScope())
        {
            Assert.True(new TargetChange(first, game.Context(game.Alice)).TryApply([hero]));
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, first, game.Alice);
        }
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        var second = await CastAt(game, game.Alice, hero);
        using (game.Game.EnterScope())
            Assert.True(new TargetChange(second, game.Context(game.Alice)).TryApply([other]));
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task CastingACopyWithADemilichTriggerDoesFireHeroic()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var hero = Listener(game, Heroic, "you gain 1 life");
        var lich = (Creature)game.Place(game.Alice, "Demilich");
        lich.ClearSummoningSickness();
        var original = game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(lich, game.Bob)]));
        script.QueueTargets([original]);
        script.QueueYesNo(true);
        script.QueueTargets([hero]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AnAuraFiresUnderTheCurrentControllerAndTheTriggerSurvivesItsSource()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var hero = Listener(game, Heroic, "you gain 1 life");
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(hero, game.Bob));
        game.SetTurn(game.Bob);
        var aura = game.Place(game.Bob, "Alexi's Cloak", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        Assert.True(await game.CastAsync(game.Bob, aura, hero));
        game.Leave(hero, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(21, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData("Whenever you cast an instant or sorcery spell that targets a creature", false, false, 1)]
    [InlineData("Whenever you cast a spell that targets a creature you control", false, true, 0)]
    [InlineData("Whenever you cast a spell that targets a creature you don't control", false, true, 1)]
    [InlineData("Whenever you cast a spell that targets an opponent or a creature an opponent controls", false, true, 1)]
    [InlineData("Whenever an opponent casts a spell that targets you or a creature you control", true, false, 1)]
    [InlineData("Whenever an opponent casts a spell that targets you or a creature you control", true, true, 0)]
    [InlineData("Whenever you cast a spell that targets one or more permanents", false, true, 1)]
    public async Task WhoControlsTheTargetAndWhoCastAreIndependent(string head, bool opponent, bool targetOpposing, int firings)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var caster = opponent ? game.Carol! : game.Alice;
        game.SetTurn(caster);
        Listener(game, head, "you gain 1 life");
        var target = TriggerEventGame.Creature(game, targetOpposing ? game.Players[^1] : game.Alice);

        await CastAt(game, caster, target);
        await game.ResolveAsync();

        Assert.Equal(20 + firings, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimHelpfulSpellsAtTheHeroOnConsecutiveCasts(bool search)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var hero = Listener(game, Heroic, "you gain 1 life");
        game.Place(game.Alice, "Grizzly Bears");
        IPlayerAgent bot = search ? BotSeat.Create(game.Alice, "boros-energy", seed: 17) : new HeuristicBotAgent();
        game.Script(game.Alice).OtherTargets = request =>
            bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();

        for (var cast = 0; cast < 2; cast++)
        {
            var spell = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
            game.AddMana(game.Alice, "G");
            Assert.True(await game.CastAsync(game.Alice, spell));
            var onStack = game.Services.Stack.GetAll().OfType<Spell>().Single(item => item.Card == spell);
            Assert.Same(hero, Assert.Single(onStack.ChosenTargets));
            await game.ResolveAsync();
        }

        var burn = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, burn));
        var aimed = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>().Single(item => item.Card == burn).ChosenTargets);
        Assert.NotSame(hero, aimed);
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Fact]
    public void DefinitionTextRetainsTheTargetPredicateAndReadsTheExistingCountTag()
    {
        var frame = TriggerProductGame.Frame(
            "Whenever an opponent casts a spell that targets you or a creature you control", "you gain 1 life");
        var type = typeof(TriggerDef);
        var text = DefinitionText.WriteValue(type, frame.When);
        Assert.Equal(frame.When, DefinitionText.ReadValue(text, type));

        var previous = DefinitionText.ReadValue(
            """{"$type":"SpellCast","who":"You","spell":null,"nth":null,"targetsAtCast":"OneOrMoreWithCount"}"""u8, type);
        Assert.IsType<TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount>(
            Assert.IsType<TriggerDef.SpellCast>(previous).TargetsAtCast);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWaitingFiringSurvivesASecondForkAndADeparture(bool stacked)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var hero = Listener(game, Heroic, "you gain 1 life");
        await CastAt(game, game.Alice, hero, game.Players[^1]);
        using (game.Game.EnterScope())
        {
            if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            game.Leave(hero, ZoneType.Exile);
            game.Game.Leave(game.Players[^1], LeaveReason.Conceded);
        }

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(21, copy.Game.Players[0].LifeTotal);
        }

        Assert.Equal(20, game.Alice.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState, from.Services.Cards);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AnnouncedTargetScanHasNoTransientAllocation(int targets)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var hero = Listener(game, Heroic, "you gain 1 life");
        var definition = TriggerProductGame.Frame(Heroic, "you gain 1 life");
        var cast = Assert.IsType<TriggerDef.SpellCast>(definition.When);
        var match = Assert.IsType<TriggerDef.SpellCast.AnnouncedTargetTest.Matching>(cast.TargetsAtCast);
        var spell = new Spell(new Instant("Fixture Announced Spell", "{G}") { Owner = game.Alice }, game.Alice);
        for (var i = 0; i < targets; i++) spell.ChosenTargets.Add(i == targets - 1 ? (object)hero : game.Bob);

        var matches = 0;
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var result = AllocationMeasurement.MeasureBytes(() =>
        {
            matches = 0;
            for (var i = 0; i < 100; i++)
                if (match.Matches(spell, hero, game.Alice)) matches++;
        });
        Assert.Equal(0L, result.RequireClean());
        Assert.Equal(targets == 0 ? 0 : 100, matches);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    private static Permanent Listener(TestGame game, string head, string effect)
    {
        var definition = CardDefinition.Creature("Fixture Hero", "", 2, 4)
            .WithAbility(TriggerProductGame.Frame(head, effect)).Build();
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
    }

    private static async Task<Spell> CastAt(TestGame game, Player player, params object[] targets)
    {
        var slots = Seq.Of(Enumerable.Repeat(TargetSpec.AnyTarget(), targets.Length).ToArray());
        var trick = CardDefinition.Instant("Fixture Aimed Spell", "{G}")
            .WithSpell(new SpellDef(slots, new EffectDef.GainLife(QuantityDef.Of(0))));
        var card = game.Place(player, (Card)DefinitionBuild.Build(trick.Build(), player), ZoneType.Hand);
        game.AddMana(player, "G");
        Assert.True(await game.CastAsync(player, card, targets));
        return game.Services.Stack.GetAll().OfType<Spell>().Single(spell => spell.Card == card);
    }
}
