using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules.Sba.Checks;

namespace Majik.Core.Abilities;

/// <summary>
/// The one move of an Equipment or Aura by an ability: equip, an Equipment that enters with its creature, and
/// "attach this Equipment to ...". It checks both objects and the current restrictions before it changes a link, so an
/// illegal bearer leaves the attachment where it was (CR 400.7, 608.2b, 701.3b). A move to another bearer gives one new
/// timestamp, the same bearer gives none (CR 613.7e, 701.3b-c). A change of control since the ability triggered or was
/// activated leaves its controller and its chosen target in place (CR 113.7a, 603.3a).
/// </summary>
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
        if (!context.SourceIsStillThatPermanent(source) || !CanAttach(source, bearer)) return false;
        if (!ReferenceEquals(source.AttachedTo, bearer)) source.AttachTo(bearer);
        return true;
    }
}
