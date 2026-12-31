using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Exile the controller's library prefix and grant ordinary play of the committed objects (CR 400.7, 611.2a).
/// Choosing a card during resolution limits the grant to that object (CR 608.2d).</summary>
internal sealed class ExileTopPlayRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Activation | InstructionHost.Trigger;

    internal override string Id => "exile-top-choose-play";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileTopForPlay),
        Hosts, ["exile the top "], RequiredText: " may play ");
    // Standalone spells use ExileTopForPlaySpellFamily and its duration proofs.
    internal override InstructionHost JoinedHosts => Hosts | InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } =
        ["exile the top ", "until end of turn", "until the end of your next turn",
            "until your next end step", "you may play ", "choose one of them"];
    internal override bool UsesOnlyController => true;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileTopForPlay;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ExileTopForPlay exile && Print(exile) is not null;
    internal override bool Joins(EffectDef effect) => Matches(effect) && !effect.ReadsAnnouncedX;
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None;
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Read(phrase.Text);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => Read(phrase.Text);
    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileTopForPlay exile ? Print(exile) : null;

    internal static EffectDef.ExileTopForPlay? Read(string text) => ExileTopForPlayPhrase.Read(SliceInfo.Lower(text));

    internal static string? Print(EffectDef.ExileTopForPlay node) => ExileTopForPlayPhrase.Print(node);
}
