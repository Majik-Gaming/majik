using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Uses the game's damage replacement preview to score proposed combat (CR 510, 615, 616).</summary>
internal static class StandingDamageForecast
{
    internal static bool Active(Player? seat) => seat?.Game?.Services.Replacements.HasStandingDamagePrevention() == true;

    internal static int Combat(Permanent attacker, Permanent? blocker, object recipient, int assigned)
    {
        var dealer = ReferenceEquals(recipient, attacker) && blocker is not null ? blocker : attacker;
        return Combat(dealer, recipient, assigned, attacker, blocker, Preview(attacker.Controller));
    }

    internal static Func<DamageIntent, DamageProposal, DamageIntent?>? Preview(Player? player, Func<ICard, bool>? departed = null) =>
        Active(player) ? player!.Game!.Services.Replacements.PreviewProposedDamageSequence(greatest: false, departed) : null;

    internal static int Combat(Permanent dealer, object recipient, int assigned, Permanent attacker, Permanent? blocker,
        Func<DamageIntent, DamageProposal, DamageIntent?>? preview) =>
        preview is null || assigned <= 0 || DamageFunnel.IntentFor(recipient, assigned, dealer, combat: true) is not { } hit
            ? assigned : preview(hit, new DamageProposal(Attacker: attacker, Blocker: blocker))?.Amount ?? 0;
}
