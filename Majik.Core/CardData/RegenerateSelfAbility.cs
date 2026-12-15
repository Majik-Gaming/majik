using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData;

/// <summary>
/// "{cost}: Regenerate this creature." (CR 602.1, 701.19a) on a card that is not built from that line: a named-card factory,
/// or an ability rebuilt for another bearer. Its effect is the definition of the line,
/// <see cref="EffectDef.Regenerate"/> of <see cref="Affected.ThisObject"/>: a source that left the battlefield and came back
/// is a new object and gets no shield (CR 400.7), and a re-sourced ability shields its bearer (CR 707.2).
/// </summary>
internal static class RegenerateSelfAbility
{
    internal static EffectDef Effect { get; } = new EffectDef.Regenerate(new Affected.ThisObject());

    /// <summary>The ability <paramref name="card"/> prints, paid with <paramref name="cost"/> mana. <paramref name="self"/> is
    /// what the printed line calls the card (CR 201.5).</summary>
    internal static ActivatedAbility Printed(ICard card, Player owner, string cost, string self = "this creature") =>
        RegenerateSelfFamily.Frame(cost, RegenerateEffectFamily.Self(self))
            .Bind(card, owner, $"{cost}: Regenerate {self}.");
}
