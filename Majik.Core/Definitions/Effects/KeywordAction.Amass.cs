using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Amass(CardSubtype Subtype) : KeywordActionKind;
}

/// <summary>CR 701.47. The ability's controller chooses one Army, including when a replacement made several.</summary>
internal sealed class AmassKeywordCase : KeywordActionCase<KeywordActionKind.Amass>
{
    private static readonly int MaxAmount = KeywordActionFamilies.Get(KeywordActionFamilies.Amass).MaxAmount;
    internal override string Id => KeywordActionFamilies.Amass;
    internal override string Prefix => "amass ";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Trigger;
    // CR 608.2c, 701.47a. A triggered instruction can amass after another step.
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Prefix;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        KeywordActionEffects.TryReadAmass(phrase.Text, out var subtype, out var count)
            ? new(new KeywordActionKind.Amass(subtype), Amount: QuantityDef.Of(count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Action: KeywordActionKind.Amass { Subtype: var subtype },
            Subject: null, Amount: QuantityDef.Fixed { Value: > 0 and var count } }
        && CreatureTypes.IsCreatureType(subtype) && count <= MaxAmount;

    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.NewToken;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        FormattableString.Invariant($"amass {((KeywordActionKind.Amass)effect.Action).Subtype}s {effect.Amount!.Printed}");

    internal override string Source(KeywordActionKind action, DefinitionSourceWriter writer) =>
        writer.Using("Majik.Core.Cards.Types", $"new KeywordActionKind.Amass(CardSubtype.{((KeywordActionKind.Amass)action).Subtype})");

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        await AmassAction.AmassAsync(context.Controller, ((KeywordActionKind.Amass)effect.Action).Subtype,
            effect.Amount!.Evaluate(context), context.Resolution.Decisions, context.Resolution.Ct, context.Resolution).ConfigureAwait(false);
}
