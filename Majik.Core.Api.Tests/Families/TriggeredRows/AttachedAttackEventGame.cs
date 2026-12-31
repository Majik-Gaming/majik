using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttachedAttackEventGame : TriggerEventGame
{
    internal const string Equipped = "Whenever equipped creature attacks";
    internal const string Enchanted = "Whenever enchanted creature attacks";

    internal override string Id => "attached-attack";

    internal override string? CannotChangeSource => "CR 301.5, 303.4: the source is the attachment, and these words refer to the creature.";
    internal override IReadOnlyList<string> Heads => [Equipped, Enchanted];

    internal static Permanent NamedCreature(Permanent source) => Assert.IsAssignableFrom<Permanent>(source.AttachedTo);

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var host = Creature(game, you);
        var other = Creature(game, you);
        host.ClearSummoningSickness();
        other.ClearSummoningSickness();
        source.AttachTo(host);
        var foes = game.Players.Where(seat => seat != you).ToArray();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([new(host, foes[^1]), new(other, foes[0])]));
        Action<int>? happened = null;
        var looked = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            happened!(1);
            looked = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(looked, "priority comes back after the attached attack trigger resolves");
    }
}
