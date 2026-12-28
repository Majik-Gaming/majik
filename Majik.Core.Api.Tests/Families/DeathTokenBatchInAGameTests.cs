using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DeathTokenBatchInAGameTests
{
    internal const string DeathHead = "When this creature dies";
    internal const string TribbleWords =
        """create X 1/1 white Tribble creature tokens with "This token can't block," where X is this creature's power""";
    internal const string BorgWords = "create X 1/1 colorless Borg artifact creature tokens, where X is its power";
    internal const string SquirrelWords = "create X tapped 1/1 green Squirrel creature tokens, where X is this creature's power";
    internal const string SpiritWords = "create X 1/1 white Spirit creature tokens with flying, where X is the number of creature cards in your graveyard";
    internal const string SquidWords = "create X 1/1 blue Squid creature tokens with islandwalk, where X is the number of +1/+1 counters on this creature";

    [Theory]
    [InlineData(TribbleWords, false)]
    [InlineData(BorgWords, false)]
    [InlineData(SquirrelWords, false)]
    [InlineData(SpiritWords, true)]
    [InlineData(SquidWords, false)]
    public void TheCountAndTokenBodyHaveOneInstruction(string words, bool readsOnEntry)
    {
        var frame = TriggerProductGame.Frame(DeathHead, words);
        Assert.Equal("creature-tokens", TriggerProduct.InstructionOf(frame.Effect)?.Id);
        Assert.Equal(words, Grammar.Engine.Start().Render(NodeKind.Effect, frame.Effect));
        var onEntry = TriggerProductGame.TryFrame("When this creature enters", words);
        Assert.Equal(readsOnEntry ? frame.Effect : null, onEntry?.Effect);
        Assert.Null(TriggerProductGame.TryFrame(DeathHead, words.Replace("where X is ", "where Y is ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathTriggerKeepsItsCountAfterTheSourceReturns(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 3)
            .WithAbility(TriggerProductGame.Frame(DeathHead, TribbleWords));
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        var first = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(first, source.Ref);
        Assert.Equal(2, source.GetEffectivePower());
        await game.ResolveAsync();

        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(5, tokens.Length);
        Assert.All(tokens, token => Assert.True(CombatAbilities.HasCantBlock(token)));
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(0, 4)]
    [InlineData(1, 2)]
    [InlineData(100, 4)]
    public async Task OneDeathProducesOnlyTheReplacementAdjustedOutput(int power, int seats)
    {
        using var game = DeathTokenBatchReleasedCardsInAGameTests.Table(seats);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        var source = (Permanent)game.Place(game.Alice, DeathTokenBatchReleasedCardsInAGameTests.Tribble);
        for (var index = 0; index < 100; index++) game.Place(game.Bob, "Forest");
        using (game.Game.EnterScope()) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, power - 1, 0));
        Assert.Equal(power, source.GetEffectivePower());
        var moves = game.Record<CardMovedEvent>();
        DiesDrawProof.Kill(game, source);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(2 * Math.Max(0, power), entries.Length);
        Assert.Equal(power > 0 ? 1 : 0, entries.Select(move => move.Simultaneous).Distinct().Count());
    }
}
