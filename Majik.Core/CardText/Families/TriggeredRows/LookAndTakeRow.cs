using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look privately and optionally reveal one card, or reveal the full prefix. Take one eligible card to hand
/// and move the rest to the bottom or graveyard (CR 401.4, 608.2d, 701.20).</summary>
internal sealed class LookAndTakeRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => "look-and-take";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.LookAndTakeToHand), Hosts,
        ["look at the top ", "reveal the top "], RequiredText: " from among them");
    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override bool UsesOnlyController => true;
    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAndTakeToHand;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAndTakeToHand look && LookAndTakePhrase.Print(look) is not null;

    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Read(phrase.Text);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => Read(phrase.Text);

    internal static EffectDef.LookAndTakeToHand? Read(string words) =>
        (words.StartsWith("look at the top ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("reveal the top ", StringComparison.OrdinalIgnoreCase))
        && words.Contains(" from among them", StringComparison.Ordinal)
            ? LookAndTakePhrase.Read(SliceInfo.Sentence(words))
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAndTakeToHand look && LookAndTakePhrase.Print(look) is { } text
            ? SliceInfo.Lower(text)
            : null;
}
