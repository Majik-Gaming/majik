using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageReceivedSelfEventGame : TriggerEventGame
{
    internal override string Id => "self-damage-received";
    internal override IReadOnlyList<string> Heads => ["Whenever this creature is dealt damage"];
    internal override bool ItNamesSource => true;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.Last(seat => seat != you);
        var dealer = Creature(game, opponent);
        var otherRecipient = Creature(game, you);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(source, 1, dealer);
            DamageFunnel.Deal(otherRecipient, 1, dealer);
        }

        // CR 704.3: lethal damage can remove the source before the trigger is put on the stack.
        game.CheckStateBasedActions();
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
