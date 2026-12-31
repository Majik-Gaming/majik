using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3a and 613.1f. Matching permanents have the quoted activated ability.</summary>
internal sealed record StaticActivatedAbilityGrant(
    ObjectFilter Recipients, ActivatedAbilityDef Activation) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Activation.Reads;
    internal string QuotedText => Words(Activation);

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [new(AbilityEffects.GrantDefinition(Selector.Permanents(Recipients), Activation))];

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients, Granted(Activation, source, keepPrintedMarker: true))],
            requireAbility: true);

    /// <summary>The quoted activated ability as a static ability gives it, each bearer's own (CR 113.7, 113.8).</summary>
    internal static GrantedAbility Granted(ActivatedAbilityDef activation, Card? granter = null, bool keepPrintedMarker = false)
    {
        // A quoted ability is offered and shown by its printed words (CR 113.1).
        var text = Words(activation);
        // The existing dedicated frame exposes a printed marker. Structural static abilities use their layer's definition.
        var definition = keepPrintedMarker ? (AbilityDef)new AbilityDef.Activated(text) : activation;
        // CR 602.5c. Each granting ability has its own limit, even when two abilities give the same words.
        // Rebuilding a bearer keeps the granting ability's identity. A new incarnation of the granter has a new ref.
        var useSlot = activation.Timing.OnceEachTurn && granter is not null ? Guid.NewGuid() : (Guid?)null;
        return new GrantedAbility(definition, bearer =>
        {
            var you = bearer.Controller ?? bearer.Owner!;
            var ability = activation.Bind(bearer, you, text);
            if (useSlot is { } slot && granter is not null)
                ability.MarkGrantedFrom(new GrantedAbilityOrigin(text, granter.Name, granter.InstanceId,
                    granter.Name, granter.InstanceId) { UseKey = new(text, GrantedBy: granter.Ref, Ability: slot) });
            return [ability];
        });
    }

    // The attached grant has a game for a single copy of its bearer and a delayed instruction (CR 603.7c, 707.2).
    internal static bool CopiesItsBearer(ActivatedAbilityDef activation) =>
        activation is { Targets.Count: 0, Effect: EffectDef.CreateTokenCopies
            { Of: CopiedObject.ThisObject, Creator: null, Count: QuantityDef.Fixed { Value: 1 }, Fate: not null } };

    /// <summary>The printed words of a quoted activated ability. A copy of the bearer with a delayed instruction about the
    /// token has words no standalone line is read by.</summary>
    internal static string Words(ActivatedAbilityDef activation) =>
        (!CopiesItsBearer(activation) ? AbilitySource.PrintedLine(activation, out _) : null)
        ?? ActivatedFrameFamily.Render(activation, Grammar.Engine.Start(), static (effect, renderer) =>
            effect is EffectDef.CreateTokenCopies copy && TokenCopyPhrase.WriteSelfWithFate(copy) is { } words
                ? words : renderer.Render(NodeKind.Effect, effect));
}
