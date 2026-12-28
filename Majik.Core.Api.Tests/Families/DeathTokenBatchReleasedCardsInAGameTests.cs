using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("a token anthem combines with live graveyard, power and entry state while leaving each token's copied body intact")]
public sealed class DeathTokenBatchReleasedCardsInAGameTests
{
    internal const string Tribble = "Tribble Cluster";
    internal const string Emulator = "Stratagem Emulator";
    internal const string Shambler = "Nested Shambler";
    internal const string Spiritkeeper = "Hallowed Spiritkeeper";
    internal const string Hierophant = "Elenda's Hierophant";
    internal const string Elenda = "Elenda, the Dusk Rose";
    internal const string Skulker = "Chasm Skulker";
    internal const string VampireWords = "create X 1/1 white Vampire creature tokens with lifelink, where X is its power";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CombatCounterPumpAndSimultaneousLordAllCountForTribbles(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        var lord = (Permanent)game.Place(game.Alice, "Koloth, Tribble Hunter");
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Tribble, "2W");
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", source);
        await game.ResolveAsync();
        Assert.Equal(6, source.GetEffectivePower());

        var moves = game.Record<CardMovedEvent>();
        DiesDrawProof.Kill(game, lord, source);
        await game.ResolveAsync();

        var tokens = DeathTokenBatchEffectGame.Tokens(game).ToArray();
        DeathTokenBatchEffectGame.ReadBatch(DeathTokenBatchInAGameTests.TribbleWords)!.Compare(game.Alice, tokens, 12);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(12, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.Equal(ZoneType.Graveyard, lord.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TribbleCopiesCanBlockAfterLosingTheQuotedAbility(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Tribble);
        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();
        var token = Assert.Single(DeathTokenBatchEffectGame.Tokens(game));
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(token, game.Alice, 1, game.Services.Zones));
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.False(BlockLegality.CanBlock(token, attacker, game.Services.Effects));
        Assert.False(BlockLegality.CanBlock(copy, attacker, game.Services.Effects));
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(copy));

        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(copy, attacker)]));
        await game.RunTurnAsync(game.Bob);

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.True(token.IsPresentOnBattlefield);
        Assert.False(copy.IsPresentOnBattlefield);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData(Emulator, "2W", DeathTokenBatchInAGameTests.BorgWords, 2, 2)]
    [InlineData(Emulator, "2W", DeathTokenBatchInAGameTests.BorgWords, 2, 4)]
    [InlineData(Shambler, "B", DeathTokenBatchInAGameTests.SquirrelWords, 1, 2)]
    [InlineData(Shambler, "B", DeathTokenBatchInAGameTests.SquirrelWords, 1, 4)]
    [InlineData(Spiritkeeper, "1WW", DeathTokenBatchInAGameTests.SpiritWords, 3, 2)]
    [InlineData(Spiritkeeper, "1WW", DeathTokenBatchInAGameTests.SpiritWords, 3, 4)]
    [InlineData(Hierophant, "2W", VampireWords, 2, 2)]
    [InlineData(Hierophant, "2W", VampireWords, 2, 4)]
    [InlineData(Elenda, "2WB", VampireWords, 2, 2)]
    [InlineData(Elenda, "2WB", VampireWords, 2, 4)]
    public async Task TheOtherDeathBatchesIncludeTheirPrintedAbilities(string name, string mana, string words, int count, int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Intangible Virtue");
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        if (name == Hierophant)
        {
            Assert.True(CombatAbilities.HasFlying(source));
            LifeGainEventGame.Gain(game, game.Alice, 2);
        }
        else if (name == Elenda)
        {
            Assert.True(CombatAbilities.HasLifelink(source));
            DiesDrawProof.Kill(game, (Permanent)game.Place(game.Bob, "Grizzly Bears"));
        }
        else if (name == Spiritkeeper)
        {
            Assert.True(CombatAbilities.HasVigilance(source));
            game.Place(game.Alice, "Forest", ZoneType.Graveyard);
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        }
        await game.ResolveAsync();
        if (name is Hierophant or Elenda) Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        DiesDrawProof.Kill(game, source);
        if (name == Spiritkeeper) game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        await game.ResolveAsync();

        var tokens = DeathTokenBatchEffectGame.Tokens(game).ToArray();
        DeathTokenBatchEffectGame.ReadBatch(words)!.Compare(game.Alice, tokens, count);
        Assert.All(tokens, token => Assert.Equal(2, token.GetEffectivePower()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSkulkersDrawCounterBecomesARealIslandwalkingSquid(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Skulker, "2U");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Opt", "U");
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", source);
        await game.ResolveAsync();
        Assert.Equal(5, source.GetEffectivePower());
        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();

        var squid = Assert.Single(DeathTokenBatchEffectGame.Tokens(game));
        DeathTokenBatchEffectGame.ReadBatch(DeathTokenBatchInAGameTests.SquidWords)!.Compare(game.Alice, [squid], 1);
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.True(BlockLegality.CanBlock(blocker, squid, game.Services.Effects));
        game.Place(game.Bob, "Island");
        Assert.False(BlockLegality.CanBlock(blocker, squid, game.Services.Effects));
    }

    internal static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 12)]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }
}
