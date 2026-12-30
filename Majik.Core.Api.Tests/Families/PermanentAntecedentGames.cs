using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class PermanentAntecedentGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheCreatureGetsTheRiderEvenWhenUntapDoesNotUntapIt(int seats, bool stunned)
    {
        using var game = NewGame(seats);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bystander = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (stunned)
        {
            target.Tap();
            target.Counters.Add(CounterType.Stun, 1);
        }

        const string words = "untap target creature. It gets +2/+2 and gains reach until end of turn";
        var spell = OrderedStepsSpellTimingTests.Built(game, words);
        var script = game.Script(game.Alice);
        script.QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().BeTrue();
        Assert.Single(script.TargetRequestsSeen);
        await game.ResolveAsync();

        target.IsTapped.Should().Be(stunned);
        target.Counters.Count(CounterType.Stun).Should().Be(0);
        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((4, 4));
        target.HasEffectiveKeyword("Reach").Should().BeTrue();
        (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()).Should().Be((2, 2));
        bystander.HasEffectiveKeyword("Reach").Should().BeFalse();
        game.Services.Effects.ExpireEndOfTurn();
        target.HasEffectiveKeyword("Reach").Should().BeFalse();
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AnEntryCanStunAnAlreadyTappedCreatureOrChooseNone(int seats, bool choose)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        var target = (Permanent)game.Place(foe, "Grizzly Bears");
        target.Tap();
        var other = (Permanent)game.Place(foe, "Hill Giant");
        var script = game.Script(game.Alice);
        script.QueueTargets(choose ? [target] : []);
        await game.EnterAsync(game.Alice, "Collector's Case");
        await game.ResolveAsync();

        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
        Assert.Contains(target, request.LegalCandidates);
        Assert.Contains(other, request.LegalCandidates);
        Assert.Equal(choose ? 2 : 0, target.Counters.Count(CounterType.Stun));
        Assert.False(other.IsTapped);
        Assert.Equal(0, other.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task BothStepsFollowTheOriginalObjectAcrossAControlChangeOnly(int seats, bool blink)
    {
        using var game = NewGame(seats);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        target.Tap();
        const string words = "put two +1/+1 counters on target creature and untap it";
        var card = OrderedStepsSpellTimingTests.Built(game, words);
        Assert.True(await game.CastAsync(game.Alice, card, target));
        if (blink)
        {
            ScenarioKit.Leave(game, target, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, target);
            target.Tap();
        }
        else game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(blink, target.IsTapped);
        Assert.Equal(blink ? 0 : 2, target.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheSpellUsesItsOwnTargetForBothSteps(int seats)
    {
        using var game = NewGame(seats);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var untouched = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = OrderedStepsSpellTimingTests.Built(game, "put two +1/+1 counters on target creature and untap it");
        first.Tap();
        second.Tap();
        untouched.Tap();
        Assert.True(await game.CastAsync(game.Alice, spell, first));
        game.Script(game.Bob).QueueYesNo(true);
        await ScenarioKit.CopyAndResolve(game, game.Bob, [second]);

        Assert.All(new[] { first, second }, target =>
        {
            Assert.False(target.IsTapped);
            Assert.Equal(2, target.Counters.Count(CounterType.PlusOnePlusOne));
        });
        Assert.True(untouched.IsTapped);
        Assert.Equal(0, untouched.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ASourceRiderAppliesToTheSamePermanentEvenIfControlChanges(int seats, bool blink)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, "Drudge Sentinel");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        if (blink)
        {
            ScenarioKit.Leave(game, source, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, source);
        }
        else game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await game.ResolveAsync();

        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(!blink, source.IsTapped);
        Assert.Equal(!blink, source.HasEffectiveKeyword("Indestructible"));
    }

    [Theory]
    [InlineData(2, "Doubling Season", 2)]
    [InlineData(4, "Solemnity", 0)]
    public async Task ACounterReplacementDoesNotChangeTheRecipientOfTheGrant(int seats, string replacement, int counters)
    {
        using var game = NewGame(seats);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Hill Giant");
        var spell = OrderedStepsSpellTimingTests.Built(game, "put a +1/+1 counter on target creature. That creature gains reach until end of turn");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        await game.ResolveAsync();

        Assert.Equal(counters, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(target.HasEffectiveKeyword("Reach"));
        Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(other.HasEffectiveKeyword("Reach"));
    }

    [Fact]
    public async Task AGameForkKeepsTheSingleTargetForBothInstructions()
    {
        using var game = NewGame(4);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        target.Tap();
        var spell = OrderedStepsSpellTimingTests.Built(game, "put two +1/+1 counters on target creature and untap it");
        Assert.True(await game.CastAsync(game.Alice, spell, target));

        var fork = SandboxGame.From(game.Players, new GameRandom(643), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        var inFork = Assert.Single(fork.State.PlayerFor(game.Alice).Zones.Battlefield.GetCards().OfType<Permanent>());
        Assert.False(inFork.IsTapped);
        Assert.Equal(2, inFork.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(target.IsTapped);
        Assert.Equal(0, target.Counters.Count(CounterType.PlusOnePlusOne));
        await game.ResolveAsync();
        Assert.Equal(inFork.IsTapped, target.IsTapped);
        Assert.Equal(inFork.Counters.Count(CounterType.PlusOnePlusOne), target.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task ScryWaitsForBothChangesAndNeedsTheChosenTargetToRemainLegal(int seats, bool leaves)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        creature.Tap();
        var scry = game.Record<KeywordActionEvent>();
        var spell = game.Place(game.Alice, "Impede Momentum", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        if (leaves) ScenarioKit.Leave(game, creature, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(leaves ? 0 : 3, creature.Counters.Count(CounterType.Stun));
        if (leaves) Assert.Empty(scry);
        else Assert.Equal(1, Assert.Single(scry).Amount);
    }

    [Theory]
    [InlineData("Tap target creature or Vehicle. That creature gains reach until end of turn.")]
    [InlineData("Tap up to two target creatures. Put a stun counter on it.")]
    [InlineData("Tap all creatures. Put a stun counter on it.")]
    [InlineData("Tap target creature. It gains reach and unknown until end of turn.")]
    [InlineData("Tap target creature. Target player gains 1 life. Put a stun counter on it.")]
    [InlineData("Tap target creature. Put that many stun counters on it.")]
    public void AnAmbiguousOrUnsupportedRiderRefusesTheWholeParagraph(string words)
    {
        var face = new CardEntity { Name = "Fixture", TypeLine = "Instant", ManaCost = "{0}", OracleText = words };
        Assert.Null(new OrderedStepsSpellFamily().Read(face, words));
    }

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }
}
