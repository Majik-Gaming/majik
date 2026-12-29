using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EnteredThisTurnInAGameTests
{
    [Fact]
    public async Task EntriesFollowIncarnationsThroughPhasingFlickerAndAFork()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var older = (Permanent)game.Place(you, "Grizzly Bears");
        var delver = (Permanent)game.Place(you, "Delver of Secrets");
        var entrant = (Permanent)await game.EnterAsync(game.Players[^1], "Ornithopter");
        var token = TokenFactory.CreateCopies(older, you, 1, game.Services.Zones).Single();
        var ledger = game.Services.TurnState;
        var oldRef = older.Ref;

        using (game.Game.EnterScope())
        {
            PhaseGroups.Apply([older, entrant], []);
            PhaseGroups.Apply([], [older, entrant]);
            delver.MdfcState!.Transform();
            older.MarkFaceDown();
            older.TurnFaceUp();
        }
        Assert.Equal(oldRef, older.Ref);
        Assert.False(ledger.DidEnterThisTurn(older));
        Assert.False(ledger.DidEnterThisTurn(delver));
        Assert.True(ledger.DidEnterThisTurn(entrant));
        Assert.True(ledger.DidEnterThisTurn(token));

        game.Leave(older, ZoneType.Exile);
        game.MoveOntoBattlefield(you, older);
        Assert.NotEqual(oldRef, older.Ref);
        Assert.True(ledger.DidEnterThisTurn(older));
        Assert.False(ledger.DidEnterThisTurn(oldRef));

        var fork = SandboxGame.From(game.Players, new GameRandom(73), Agent, game.Services.Stack,
            ledger, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var copied = (Permanent)fork.State.CardMap[older.InstanceId];
        Assert.True(fork.Game.Services.TurnState.DidEnterThisTurn(copied));

        var restore = ledger.RememberForReversal();
        var afterFork = (Permanent)await game.EnterAsync(you, "Llanowar Elves");
        Assert.True(ledger.DidEnterThisTurn(afterFork));
        Assert.False(fork.Game.Services.TurnState.DidEnterThisTurn(afterFork.Ref));
        restore();
        Assert.False(ledger.DidEnterThisTurn(afterFork.Ref));
        Assert.True(ledger.DidEnterThisTurn(older));

        static ScriptedAgent Agent(Player _) => new() { PlainAnswers = true };
    }

    [Fact]
    public void AForkRemembersAManifestedLandAndATokenThatIsGone()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var old = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Forest", ZoneType.Library);
        var ledger = game.Services.TurnState;
        // CR 708.2. The face-down permanent and the land under it are one object.
        var manifested = ManifestEffect.Resolve(you, game.Services.Zones)!;
        var token = TokenFactory.CreateCopies(old, you, 1, game.Services.Zones).Single();
        var gone = token.Ref;
        game.Leave(token, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.True(ledger.DidEnterThisTurn(manifested));
        Assert.True(ledger.DidEnterThisTurn(gone));

        var fork = SandboxGame.From(game.Players, new GameRandom(73), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, ledger, EmbeddedCardRepository.Shared);
        var copy = fork.Game.Services.TurnState;
        Assert.True(copy.DidEnterThisTurn((Permanent)fork.State.CardMap[manifested.InstanceId]));
        Assert.True(copy.DidEnterThisTurn(gone));
        Assert.DoesNotContain(copy.PermanentsEnteredThisTurn, permanent => permanent.Ref == gone);
        Assert.False(copy.DidEnterThisTurn(old.Ref));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnExtraTurnStartsWithItsOwnBattlefieldEntries(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Forest", ZoneType.Library);
        var first = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant", ZoneType.Hand);
        var ledger = game.Services.TurnState;
        Assert.True(ledger.DidEnterThisTurn(first));
        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.False(ledger.DidEnterThisTurn(first));
            game.MoveOntoBattlefield(you, second);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(you, 1, 2);

        Assert.False(ledger.DidEnterThisTurn(first));
        Assert.True(ledger.DidEnterThisTurn(second));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenMadeByAnOlderSpellFactoryStillRecordsItsEntry(int seats)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        var creature = game.Place(foe, "Hill Giant");
        var spell = game.Place(game.Alice, "Beast Within", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");

        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(foe.Zones.Battlefield.CardsView));
        Assert.True(token.IsToken);
        Assert.True(game.Services.TurnState.DidEnterThisTurn(token));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFollowingInstructionSeesTokensFromTheSameResolution(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var old = (Permanent)game.Place(you, "Grizzly Bears");
        var filter = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & new ObjectFilter.EnteredThisTurn();
        var instructions = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.CreateCreatureTokens(QuantityDef.Of(2), 1, 1, ManaColor.White, Seq.Of(CardSubtype.Soldier), default),
            new EffectDef.PutCounters(new Affected.Each(Selector.Permanents(filter), distributive: true), CounterType.PlusOnePlusOne, 1)));
        var source = CardDefinition.Artifact("Fixture token maker", "{1}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default, instructions, TimingDef.AnyTime)).Build();
        var permanent = game.Place(you, (Permanent)DefinitionBuild.Build(source, you));
        Assert.True(await game.ActivateAsync(you, Assert.Single(permanent.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token => Assert.Equal(1, token.Counters.Count(CounterType.PlusOnePlusOne)));
        Assert.Equal(0, old.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
