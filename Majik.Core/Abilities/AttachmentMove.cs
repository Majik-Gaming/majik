using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules.Sba.Checks;

namespace Majik.Core.Abilities;

/// <summary>CR 400.7, 701.3, 613.7e. Move the original attachment only if the new host is legal.</summary>
internal static class AttachmentMove
{
    internal static bool CanAttach(Permanent source, Permanent bearer)
    {
        if (!source.IsPresentOnBattlefield) return false;
        if (CurrentCharacteristics.HasSubtype(source, CardSubtype.Aura))
            return CurrentCharacteristics.HasType(source, CardType.Enchantment) && AuraEnchant.CanEnchant(source, bearer);
        return CurrentCharacteristics.HasSubtype(source, CardSubtype.Equipment)
            && AttachmentLegalityCheck.IsLegalEquipmentBearer(source, bearer);
    }

    internal static bool Try(ResolutionContext context, Permanent source, Permanent bearer)
    {
        if (!context.SourceIsStillThatPermanent(source) || ReferenceEquals(source.AttachedTo, bearer)
            || !CanAttach(source, bearer)) return false;
        source.AttachTo(bearer);
        return true;
    }
}
