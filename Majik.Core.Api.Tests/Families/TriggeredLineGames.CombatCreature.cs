using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    private const string BlocksCreature = "Whenever ~ blocks a creature";
    private const string HitsCreature = "Whenever ~ deals combat damage to a creature";

    private static async Task MeetCreatureInCombat(TestGame game, Player you, Player foe, TriggeredWords words,
        Permanent source, Board board, bool sourceLeaves)
    {
        var blocks = words.Trigger == BlocksCreature;
        var body = CardDefinition.Creature("Fixture Combat Partner", "", 1, 12)
            .WithKeyword(blocks ? "Vigilance" : "Flying");
        var partner = (Permanent)game.Place(foe, (Card)DefinitionBuild.Build(body.Build(), foe));
        partner.ClearSummoningSickness();
        source.ClearSummoningSickness();
        var (active, defending) = blocks ? (foe, you) : (you, foe);
        var (attacker, blocker) = blocks ? (partner, source) : (source, partner);
        game.SetTurn(active);
        if (attacker.HasType(CardType.Land) && !attacker.IsEffectivelyCreature())
        {
            var snow = game.Place(you, "Snow-Covered Island");
            var island = game.Place(you, "Island");
            game.Script(you).QueueManaFrom(snow, island);
            var animation = Assert.Single(attacker.Abilities.OfType<IActivatedAbility>(), a => a is not IManaAbility);
            game.Script(you).QueuePriority(new PriorityAction.ActivateAbility(animation, []));
        }
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        game.Script(active).QueueAttackers(new CombatPlan([new(attacker, defending)]));
        game.Script(defending).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        var step = blocks ? StepStateType.DeclareBlockers : StepStateType.CombatDamage;

        Moment? before = null;
        Snap? after = null;
        game.Script(active).QueuePriorityAt(step, _ =>
        {
            if (sourceLeaves) Leave(game, source);
            before = Look(game, words, source, you, targets, [attacker], board, entrant: partner);
            game.Script(active).QueuePriorityAt(step, _ =>
            {
                after = Capture(game, words);
                return PriorityAction.Pass;
            });
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(active);
        Assert.NotNull(before);
        Assert.NotNull(after);
        Compare(game, you, words, before, after);
    }
}
