using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "return target ... card from your graveyard to your hand" or "to the battlefield", tapped or not, and "put target ...
/// card from your graveyard on top of your library" (CR 400.7, 603.3d, 608.2b): one card, "up to one", or two or "up to
/// two", which move together (CR 603.6a). The words are <see cref="GraveyardTargetPhrase"/>'s; "another" is measured from
/// the source (CR 115.1, 603.10a).
/// </summary>
internal sealed class ReturnFromGraveyardRow : TriggerInstructionRow
{
    internal override string Id => "return-from-graveyard";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ReturnFromGraveyard
        { Who: Affected.Target { JoinedSource: null } or Affected.DepartedSource or Affected.GraveyardSource };

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["return "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard
        { Who: Affected.Target { JoinedSource: null }, To: ReturnTo.Hand or ReturnTo.Battlefield,
            MayReturn: false, OpponentChoosesOne: false };

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith("return ", StringComparison.Ordinal)
        && phrase.Text.Contains(" from your graveyard", StringComparison.Ordinal)
        && grammar.Read<EffectDef.ReturnFromGraveyard>(NodeKind.Effect, phrase) is { } back && MatchesJoined(back) ? back : null;

    // Only a self-death supplies the graveyard arrival (CR 400.7e).
    // The artifact's older line family still owns its existing records.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition)
    {
        if (effect is not EffectDef.ReturnFromGraveyard returned) return true;
        if (returned.Who is Affected.GraveyardSource)
            return TriggerProduct.EventOf(trigger)?.ZoneFor(effect) == ZoneType.Graveyard;

        return returned.Who is not Affected.DepartedSource
            || trigger is TriggerDef.DiesSelf { PrintedReference: not ArtifactEntryDestroyPermanentFamily.ThisArtifact };
    }

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.DepartedSource or Affected.GraveyardSource }
            ? effect is EffectDef.ReturnFromGraveyard { To: ReturnTo.Hand, MayReturn: false } && targets.Count == 0
            : targets is [{ Max: 1 or 2 } slot] && (slot.Min == 0 || slot.Min == slot.Max)
        && slot is { Rules: { DistinctFromRequest: null, ControlledByRequest: null }, Filter:
            ZoneSelector { Zone: ZoneType.Graveyard } or GraveyardManaValueSelector { Basis.Zone: ZoneType.Graveyard }
            or AnnouncedXSelector { Basis: ZoneSelector { Zone: ZoneType.Graveyard } } };

    internal static bool ReadsCastX(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.ReturnFromGraveyard && frame.Targets is [{ Filter: AnnouncedXSelector }];

    internal static bool BindsX(TriggeredAbilityDef frame) => ReadsCastX(frame)
        || frame.Effect is EffectDef.ReturnFromGraveyard && frame.Targets is [{ Filter: GraveyardManaValueSelector { Inline: false } }];

    // The joined return keeps its own choice (CR 608.2d). A lone return uses the frame's optional prompt.
    private const string May = "you may ";
    private const string ReturnSource = "return this card from your graveyard to your hand";

    internal override bool Joins(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard
        { MayReturn: true, To: ReturnTo.Hand, Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } };

    internal static EffectDef? ReadSource(string words) =>
        words == ReturnSource ? new EffectDef.ReturnFromGraveyard(new Affected.GraveyardSource(), new ReturnTo.Hand()) : null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.AsStep && phrase.Text.StartsWith(May, StringComparison.Ordinal)
            && session.Read<EffectDef.ReturnFromGraveyard>(NodeKind.Effect, phrase with { Text = phrase.Text[May.Length..] }) is { } back
            ? back with { MayReturn = true } : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.GraveyardSource, To: ReturnTo.Hand, MayReturn: false }
            ? ReturnSource
            : effect is EffectDef.ReturnFromGraveyard { MayReturn: true } back
                ? May + renderer.Render(NodeKind.Effect, back with { MayReturn = false })
                : null;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is not EffectDef.ReturnFromGraveyard { Who: Affected.DepartedSource };
}
