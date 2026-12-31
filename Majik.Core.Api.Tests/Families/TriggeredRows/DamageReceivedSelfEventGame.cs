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

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is SeparateTargetDamageInstructionGame || then is DamageInstructionGame && CanTargetSource(words)
            ? "CR 104.4b: dealing damage to the source can repeat this trigger indefinitely." : null;

    private static bool CanTargetSource(string words) =>
        words.EndsWith("any target", StringComparison.Ordinal)
        || words.Contains("any target equal to", StringComparison.Ordinal)
        || words.EndsWith("target creature", StringComparison.Ordinal) && !words.EndsWith("another target creature", StringComparison.Ordinal)
        || words.Contains("target creature, where", StringComparison.Ordinal)
        || words.EndsWith("damage to each creature with flying", StringComparison.Ordinal)
        || words.EndsWith("target creature or planeswalker", StringComparison.Ordinal);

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
