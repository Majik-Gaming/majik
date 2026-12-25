using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"create a token that's a copy of this creature", "... of that creature", "... of it", "... of target creature
/// you control(, except ...)", one token or two (CR 603.3d, 608.2b, 608.2h, 707.2, 707.9): the words
/// <see cref="TokenCopyPhrase"/> reads.</summary>
internal sealed class TokenCopyRow : TriggerInstructionRow
{
    internal override string Id => "token-copy";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateTokenCopies;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreateTokenCopies { Count: QuantityDef.Fixed { Value: 1 or 2 } };

    // "Up to one" target creature too; several targets have no game.
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.CreateTokenCopies { Of: CopiedObject.Target } ? One(targets, ZoneType.Battlefield) : targets.Count == 0;

    // CR 603.5: "you may" is chosen as the ability resolves.
    internal override bool MayBeOptional(EffectDef effect) => true;

    // A copy of the source reads nothing an earlier step did.
    internal override bool Joins(EffectDef effect) =>
        effect is EffectDef.CreateTokenCopies { Of: CopiedObject.ThisObject };

    // A limit of the engine, not of the rules: see TriggerOffer.Once.
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Once
        | ((EffectDef.CreateTokenCopies)effect).Of switch
        {
            CopiedObject.ThisObject self => Named(self.PrintedReference, TriggerOffer.Source),
            CopiedObject.TriggeringPermanent => TriggerOffer.Object,
            _ => TriggerOffer.None,
        };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => TokenCopyPhrase.ReadTriggered(phrase, session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        TokenCopyPhrase.WriteTriggered(effect, renderer.Target);
}
