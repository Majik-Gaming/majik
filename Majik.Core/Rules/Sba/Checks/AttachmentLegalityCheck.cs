using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5m, n, p — Auras illegally attached (CR 303.4c: to nothing, to
/// an object that left, or to one the enchant ability does not allow) go to graveyard;
/// Equipment / Fortifications attached to an illegal permanent become
/// unattached. Protection makes the attachment illegal (CR 702.16c-d).</summary>
public sealed class AttachmentLegalityCheck : IStateBasedActionCheck
{
    public string Name => "AttachmentLegality";

    public ValueTask<bool> ExecuteAsync(SbaContext ctx) => ValueTask.FromResult(Execute(ctx));

    private static bool Execute(SbaContext ctx)
    {
        var anyExecuted = false;
        foreach (var perm in ctx.Permanents)
        {
            if (perm.Zone != ZoneType.Battlefield) continue;
            var isAura = CurrentTypes.HasType(perm, CardType.Enchantment) && CurrentTypes.HasSubtype(perm, CardSubtype.Aura);
            if (isAura)
            {
                if (perm.Enchanted is { } host && CardData.AuraEnchant.CanEnchant(perm, host)) continue;
                perm.Unattach();
                MoveAuraToGraveyard(ctx, perm, "no legal attachment");
                anyExecuted = true;
                continue;
            }

            var bearer = perm.AttachedTo;
            if (bearer is null && !perm.IsAttachedToAnObjectThatIsGone) continue;
            // CR 704.5p: what is no Aura, Equipment or Fortification (one that was a copy of an Equipment until end of
            // turn) is attached to nothing.
            if (bearer is not null && (CurrentTypes.HasSubtype(perm, CardSubtype.Equipment) && IsLegalEquipmentBearer(perm, bearer)
                || CurrentTypes.HasSubtype(perm, CardSubtype.Fortification) && IsLegalFortificationBearer(perm, bearer))) continue;
            perm.Unattach();
            ctx.EventBus?.Publish(new StateBasedActionExecutedEvent($"{perm.Name} unattached — illegal bearer"));
            anyExecuted = true;
        }
        return anyExecuted;
    }

    /// <summary>Rule 301.5c and 702.16d. Whether an Equipment can be attached to this bearer.</summary>
    internal static bool IsLegalEquipmentBearer(Permanent equipment, Permanent bearer) =>
        !ReferenceEquals(equipment, bearer) && IsOnBattlefieldWithoutProtection(equipment, bearer)
        && !equipment.IsEffectivelyCreature() && bearer.IsEffectivelyCreature();

    // CR 301.6.
    private static bool IsLegalFortificationBearer(Permanent fortification, Permanent bearer) =>
        IsOnBattlefieldWithoutProtection(fortification, bearer)
        && !fortification.IsEffectivelyCreature() && CurrentTypes.HasType(bearer, CardType.Land);

    private static bool IsOnBattlefieldWithoutProtection(Permanent attachment, Permanent bearer) =>
        bearer.Zone == ZoneType.Battlefield && !Protection.IsProtectedFrom(bearer, attachment);

    /// <summary>The one way a state-based action puts an Aura into its
    /// owner's graveyard (CR 704.5m; <see cref="RoleCheck"/>, 704.5z).</summary>
    internal static void MoveAuraToGraveyard(SbaContext ctx, Permanent aura, string why)
    {
        ctx.PutIntoGraveyard(aura, $"Aura {aura.Name} put into graveyard — {why}");
    }
}
