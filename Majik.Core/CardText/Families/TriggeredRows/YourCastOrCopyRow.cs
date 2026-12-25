using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you cast or copy [a kind of] spell" (CR 601.2i, 707.10): once for each matching spell the ability's
/// controller casts and once for each matching copy put on the stack under their control. It offers no spell: the
/// instructions paired with it read none.</summary>
internal sealed class YourCastOrCopyRow : TriggerEventRow
{
    internal override string Id => "your-cast-or-copy";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.SpellCastOrCopied;
}
