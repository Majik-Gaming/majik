using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageReceivedSelfEventGame : TriggerEventGame
{
    internal override string Id => "self-damage-received";
    internal const string Head = "Whenever this creature is dealt damage";
    internal const string CombatHead = "Whenever this creature is dealt combat damage";

    internal override IReadOnlyList<string> Heads => [Head, CombatHead];
    internal override string? NoDamageAmount(string head) => null;
    internal override bool ItNamesSource => true;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is SeparateTargetDamageInstructionGame || then is DamageInstructionGame && CanTargetSource(words)
            && !(head == Head && words.EndsWith("that much damage to any target", StringComparison.Ordinal))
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
        // The line proof sets up its own damage trigger. Keep the hit nonlethal when possible so
        // separate printed death triggers do not enter this fixture's observation (CR 704.5g).
        var damage = Math.Clamp(source.GetEffectiveToughness() - 1, 1, 5);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(source, damage, dealer, combat: head == CombatHead);
            DamageFunnel.Deal(otherRecipient, 1, dealer);
        }

        // CR 704.3: lethal damage can remove the source before the trigger is put on the stack.
        game.CheckStateBasedActions();
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
