using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EnchantedPlayerAttackedEventGame : TriggerEventGame
{
    internal override string Id => "enchanted-player-attacked";

    internal override bool NamesPlayer(string head) => true;

    internal override string? CannotChangeSource => "CR 303.4: the Aura enchants a player, and these words refer to a creature source.";
    internal override IReadOnlyList<string> Heads => [PlayerAuraInAGameTests.Head];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var defender = game.Players.Last(player => player != you);
        source.AttachAura(defender);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, you,
            (PlayerAuraInAGameTests.Ready(game, you), defender),
            (PlayerAuraInAGameTests.Ready(game, you), defender),
            (PlayerAuraInAGameTests.Ready(game, you), defender));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
