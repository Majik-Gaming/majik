using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look privately and optionally reveal one card, or reveal the full prefix. Take one eligible card to hand
/// and move the rest to the bottom or graveyard (CR 401.4, 608.2d, 701.20).</summary>
internal sealed class LookAndTakeRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => "look-and-take";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.LookAndTakeToHand), Hosts,
        ["look at the top card of your library. ", "look at the top ", "reveal the top "]);
    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override bool UsesControllerAlone(EffectDef effect) => Needs(effect) == TriggerOffer.None;
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.LookAndTakeToHand { OnMiss: EffectDef.PutCounters }
            ? TriggerOffer.SourcePermanent : TriggerOffer.None;
    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAndTakeToHand;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAndTakeToHand look && LookAndTakePhrase.Print(look) is not null;

    internal override bool Joins(EffectDef effect) =>
        effect is EffectDef.LookAndTakeToHand { Count: > 1, OnMiss: null } && Matches(effect);
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Read(phrase.Text, phrase.Card);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        Read(phrase.Text, phrase.Card) is { Count: > 1, OnMiss: null } look ? look : null;

    internal static EffectDef.LookAndTakeToHand? Read(string words, CardData.CardEntity? card = null) =>
        words.StartsWith("look at the top card of your library. ", StringComparison.OrdinalIgnoreCase)
        || (words.StartsWith("look at the top ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("reveal the top ", StringComparison.OrdinalIgnoreCase))
        && words.Contains(" from among them", StringComparison.Ordinal)
            ? LookAndTakePhrase.Read(SliceInfo.Sentence(words), card)
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAndTakeToHand look && LookAndTakePhrase.Print(look, renderer) is { } text
            ? SliceInfo.Lower(text)
            : null;
}
