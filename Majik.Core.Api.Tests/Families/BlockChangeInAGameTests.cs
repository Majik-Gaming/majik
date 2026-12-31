using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class BlockChangeInAGameTests
{
    [Fact]
    public void BlockDamageReadsThePrintedSourceAndRecipient()
    {
        var card = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName("Battle Strain")!;
        var text = card.OracleText!;
        var cut = text.IndexOf(", ", StringComparison.Ordinal);
        var grammar = Majik.Core.CardText.Grammar.Engine.Start(card);
        var trigger = Assert.IsType<Majik.Core.Definitions.TriggerDef.BlockChange>(grammar.Read<Majik.Core.Definitions.TriggerDef>(
            Majik.Core.CardText.NodeKind.Trigger, new(text[..cut], card)));
        var row = new Majik.Core.CardText.Families.DamageRow();
        var words = Majik.Core.CardText.Families.TriggerProduct.EffectWords(text[(cut + 2)..].TrimEnd('.'), card, trigger);
        var effect = Assert.IsType<Majik.Core.Definitions.EffectDef.DealDamage>(row.Read(words, grammar));
        Assert.True(row.Matches(effect));
        Assert.True(Majik.Core.CardText.Families.TriggerProduct.Allows(new Majik.Core.CardText.Families.BlockChangeRow(), trigger, row, effect));
        var frame = Assert.IsType<Majik.Core.Definitions.TriggeredAbilityDef>(
            Majik.Core.CardText.Grammar.Engine.ReadAbilitySyntax<Majik.Core.Definitions.TriggeredAbilityDef>(text, card, out _));
        Assert.Equal(text, grammar.Render(Majik.Core.CardText.NodeKind.Ability, frame));
        Assert.NotNull(new Majik.Core.CardText.Families.TriggeredLineFamily().Read(card, text));
    }
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Majik.Core.Api.Tests.DeckValidation.Validates("Battle Strain", 1)]
    public async Task OneCreatureBlockingTwoAttackersCostsOneLife(int seats)
    {
        using var game = Seats(seats);
        var defender = game.Players[^1];
        game.Place(game.Alice, "Battle Strain");
        var blocker = (Permanent)game.Place(defender, "Palace Guard");
        var first = Bear(game, game.Alice);
        var second = Bear(game, game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, defender), new(second, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, first), new(blocker, second)]));
        var life = new List<int>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(game.Game.Combat!.IsBlocked(first));
            Assert.True(game.Game.Combat.IsBlocked(second));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            life.Add(defender.LifeTotal);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([19], life);
    }
}
