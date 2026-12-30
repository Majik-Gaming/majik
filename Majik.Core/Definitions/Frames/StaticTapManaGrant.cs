using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 605.1a, 611.3a, 613.1f. Each current member has the tap mana abilities of <paramref name="Granted"/>:
/// one for each output, bound to the member, so it is the member that taps and is sacrificed. Under a level bar
/// the grant is there only while its source is that level (CR 717.2a).</summary>
internal sealed record StaticTapManaGrant(ObjectFilter Affected, TapManaDef Granted) : FrameDef
{
    /// <summary>"Treasures you control have "{T}, Sacrifice this artifact: Add two mana of any one color.""
    /// (Alchemist's Talent, Goldspan Dragon).</summary>
    internal static StaticTapManaGrant TwoOfAnyColorForTreasures { get; } = new(
        ObjectFilter.Is(CardSubtype.Treasure) & ObjectFilter.YouControl,
        new TapManaDef(Seq.Of("{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}", "{G}{G}"), SacrificeSelf: true));

    internal override string? SourceIn(CardText.DefinitionSourceWriter writer) =>
        this with { SourceParagraph = null } == TwoOfAnyColorForTreasures
            ? writer.Using("Majik.Core.Definitions", "StaticTapManaGrant.TwoOfAnyColorForTreasures") : null;

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [new(AbilityEffects.GrantDefinition(
            Host is { } host ? Selector.AttachedToMatching(host) : Selector.Permanents(Affected), Granted))];

    private ObjectFilter? Host => Affected is ObjectFilter.And(ObjectFilter.IsTheAttachedHost, var host) ? host : null;

    internal override void Materialize(FrameBuildContext context)
    {
        if (!Granted.IsPlainTap)
            throw new InvalidOperationException("A static tap mana grant gives abilities that only tap, or tap and sacrifice.");
        context.WhileOnBattlefield(this, source => [EffectOn(source)], requireAbility: true, inASection: true);
    }

    private DefinedStaticEffect EffectOn(Permanent source)
    {
        // Each registration has its own granted definition instance, even when several copies grant the same mana.
        var (affected, definition) = (Affected, Granted with { });
        var outputs = definition.Outputs.Select(ManaCost.Parse).ToArray();
        var ability = new GrantedAbility(definition, bearer =>
        {
            var controller = bearer.Controller ?? bearer.Owner!;
            var canActivate = ManaRead.GrantedTap(source, bearer, definition, affected);
            return [.. outputs.Select(mana => definition.Plain(bearer, controller, mana, canActivate))];
        });
        return Host is { } host ? AbilityEffects.AttachedHas(source, host, ability)
            : AbilityEffects.PermanentsHave(source, affected, ability);
    }
}
