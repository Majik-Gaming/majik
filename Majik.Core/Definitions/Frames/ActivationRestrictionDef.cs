using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 602.5, 605.1a, 606.3 and 607.2d. Stops activations from live permanents,
/// the current attachment host, or all sources with the object's chosen name.</summary>
public sealed record ActivationRestrictionDef(ObjectFilter? Permanents, bool AlsoMana, bool ChosenName = false) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => ChosenName ? [new LinkDef.Chosen(ChoiceSlot.CardName)] : [];

    internal override void Materialize(FrameBuildContext context)
    {
        if (Permanents is { } filter && (ChosenName || !LiveDefinition.Supports(filter)))
            throw new NotSupportedException($"Unsupported activation source filter: {filter}.");
        context.WhileOnBattlefield(this, new FrameBuildContext.StaticAbility(), (source, ability) => () => RegisterOn(source, ability));
    }

    internal Action RegisterOn(Permanent source, Majik.Core.Abilities.IAbility ability) =>
        ChosenName ? RegisterName(source, ability) : StaticActivationRestriction.Register(source,
            (card, _) => source.HasAttachedAbility(ability) && card is Permanent { IsPresentOnBattlefield: true } permanent
                && (Permanents is null ? ReferenceEquals(source.AttachedTo, permanent)
                    : source.Controller is { } you
                        && LiveDefinition.Matches(Permanents, new LiveScope(source, you, source.ActiveEffects), permanent)),
            AlsoMana);

    private Action RegisterName(Permanent source, Majik.Core.Abilities.IAbility ability)
    {
        if (CardNameChoice.ChosenFor(source) is not { } name) return static () => { };
        var token = new object();
        ActivatedAbilityRestrictions.AddNameRestriction(token, name, AlsoMana, ability);
        return () => ActivatedAbilityRestrictions.RemoveNameRestriction(token);
    }
}
