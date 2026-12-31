using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ObjectAttackEventGame : TriggerEventGame
{
    internal const string Any = "Whenever a creature attacks";
    internal const string Yours = "Whenever a creature you control attacks";
    internal const string AtYou = "Whenever a creature attacks you";

    internal override string Id => "object-attack";
    internal override IReadOnlyList<string> Heads => [Any, Yours, AtYou];

    internal static Player Defends(TestGame game, Player you, string head) =>
        head == Yours ? InstructionGame.Opponent(game, you) : you;

    internal static Permanent MatchingAttacker(TestGame game, Player you, string head) =>
        Assert.Single(game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()),
            card => card.IsAttacking() && CombatStatus.Of(card)?.DefendingPlayerOf(card) == Defends(game, you, head));

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = InstructionGame.Opponent(game, you);
        var active = head == Yours ? you : other;
        var defender = Defends(game, you, head);
        var first = Creature(game, active);
        var second = Creature(game, active);
        game.SetTurn(active, StepStateType.DeclareAttackers);
        if (head == AtYou && game.Players.FirstOrDefault(player => player != active && player != you) is { } another)
            await DefendingPlayerDamageInAGameTests.Declare(game, active, (first, defender), (second, another));
        else
            await DefendingPlayerDamageInAGameTests.Declare(game, active, (first, defender));
        await DefendingPlayerDamageInAGameTests.Announce(game, active);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
