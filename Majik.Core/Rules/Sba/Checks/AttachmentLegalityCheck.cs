using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5m, n, p — Auras illegally attached (CR 303.4c: to nothing, to
/// an object that left, or to one the enchant ability does not allow) go to graveyard;
/// Equipment / Fortifications attached to an illegal permanent become
/// unattached. Protection makes the attachment illegal (CR 702.16c-d).</summary>
public sealed class AttachmentLegalityCheck : IStateBasedActionCheck
{
    public string Name => "AttachmentLegality";

    public void Find(SbaContext ctx)
    {
        foreach (var perm in ctx.Permanents)
        {
            if (!perm.IsPresentOnBattlefield) continue;
            var isAura = CurrentCharacteristics.HasType(perm, CardType.Enchantment) && CurrentCharacteristics.HasSubtype(perm, CardSubtype.Aura);
            if (isAura)
            {
                if (perm.Enchanted is { } host && CardData.AuraEnchant.CanEnchant(perm, host)) continue;
                // CR 702.26i. A returning Aura can keep its link to a host that is still phased out.
                if (perm.RetainedAttachedTo is { IsPhasedOut: true }) continue;
                FindAuraDeparture(ctx, perm, "no legal attachment");
                continue;
            }

            var bearer = perm.AttachedTo;
            if (bearer is null && !perm.IsAttachedToAnObjectThatIsGone) continue;
            // CR 704.5p: a permanent without any of these attachment types must detach.
            if (bearer is not null && (CurrentCharacteristics.HasSubtype(perm, CardSubtype.Equipment) && IsLegalEquipmentBearer(perm, bearer)
                || CurrentCharacteristics.HasSubtype(perm, CardSubtype.Fortification) && IsLegalFortificationBearer(perm, bearer))) continue;
            ctx.Add(new DetachPermanent(new(perm), $"{perm.Name} unattached — illegal bearer"));
        }
    }

    /// <summary>Rule 301.5c and 702.16d. Whether an Equipment can be attached to this bearer.</summary>
    internal static bool IsLegalEquipmentBearer(Permanent equipment, Permanent bearer) =>
        !ReferenceEquals(equipment, bearer) && IsOnBattlefieldWithoutProtection(equipment, bearer)
        && !equipment.IsEffectivelyCreature() && bearer.IsEffectivelyCreature();

    // CR 301.6.
    private static bool IsLegalFortificationBearer(Permanent fortification, Permanent bearer) =>
        IsOnBattlefieldWithoutProtection(fortification, bearer)
        && !fortification.IsEffectivelyCreature() && CurrentCharacteristics.HasType(bearer, CardType.Land);

    private static bool IsOnBattlefieldWithoutProtection(Permanent attachment, Permanent bearer) =>
        bearer.IsPresentOnBattlefield && !Protection.IsProtectedFrom(bearer, attachment);

    /// <summary>The one way a state-based action puts an Aura into its
    /// owner's graveyard (CR 704.5m; <see cref="RoleCheck"/>, 704.5z).</summary>
    internal static void FindAuraDeparture(SbaContext ctx, Permanent aura, string why)
    {
        ctx.Add(new SendToGraveyard(new(aura), $"Aura {aura.Name} put into graveyard — {why}"));
    }
}
