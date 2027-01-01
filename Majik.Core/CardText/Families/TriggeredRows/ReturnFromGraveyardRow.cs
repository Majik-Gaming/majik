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
        { Who: Affected.Target { JoinedSource: null } or Affected.DepartedSource or Affected.GraveyardSource or Affected.ArrivedAfterDeparture }
        || effect is EffectDef.ReturnFromGraveyard returns && GraveyardReturnEffectFamily.PrintNamedReturn(returns) is not null;

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["return "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard
        { Who: Affected.Target { JoinedSource: null }, To: ReturnTo.Hand or ReturnTo.Battlefield,
            MayReturn: false, OpponentChoosesOne: false };

    // In a trigger only the dying permanent's own return is a step (CR 603.10a): it takes no target. A targeted one is refused there.
    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) => host == InstructionHost.Trigger
        ? effect is EffectDef.ReturnFromGraveyard
            { Who: Affected.DepartedSource, MayReturn: false, To: ReturnTo.Battlefield { UnderOwnersControl: true } }
        : MatchesJoined(effect);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith("return ", StringComparison.Ordinal)
        && (phrase.Referent == Referent.DepartedSource && host == InstructionHost.Trigger
            || phrase.Text.Contains(" from your graveyard", StringComparison.Ordinal))
        && grammar.Read<EffectDef.ReturnFromGraveyard>(NodeKind.Effect, phrase) is { } back && MatchesJoined(back, host) ? back : null;

    // The self-death and watched departure each supply their own arrival (CR 400.7e).
    // The artifact's older line family still owns its existing records.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition)
    {
        if (effect is not EffectDef.ReturnFromGraveyard returned) return true;
        if (returned.Who is Affected.ArrivedAfterDeparture)
            return trigger is TriggerDef.ObjectLeaves departure && departure.CanReturnArrival(returned.To);
        if (returned.Who is Affected.GraveyardSource)
            return TriggerProduct.EventOf(trigger)?.ZoneFor(effect) == ZoneType.Graveyard;

        return returned.Who is not Affected.DepartedSource
            || trigger is TriggerDef.DiesSelf { PrintedReference: not ArtifactEntryDestroyPermanentFamily.ThisArtifact };
    }

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ReturnFromGraveyard
            { Who: Affected.ArrivedAfterDeparture or Affected.YourGraveyardCards or Affected.AllGraveyardCards,
                MayReturn: false, OpponentChoosesOne: false }
            ? targets.Count == 0
        : effect is EffectDef.ReturnFromGraveyard { Who: Affected.DepartedSource or Affected.GraveyardSource }
            ? effect is EffectDef.ReturnFromGraveyard { MayReturn: false } own && targets.Count == 0
                && (own.To is ReturnTo.Hand
                    || own is { Who: Affected.DepartedSource, To: ReturnTo.Battlefield { UnderOwnersControl: true } })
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

    internal static EffectDef? ReadArrival(string words)
    {
        if (words == "put that card on top of your library")
            return new EffectDef.ReturnFromGraveyard(new Affected.ArrivedAfterDeparture(), new ReturnTo.LibraryTop());
        const string card = "return that card ";
        const string it = "return it ";
        var saysIt = words.StartsWith(it, StringComparison.Ordinal);
        if (!saysIt && !words.StartsWith(card, StringComparison.Ordinal)) return null;
        var destination = words[(saysIt ? it.Length : card.Length)..];
        ReturnTo? to = destination switch
        {
            "to its owner's hand" => new ReturnTo.Hand(),
            "to the battlefield under your control" => new ReturnTo.Battlefield(),
            "to the battlefield under its owner's control" => new ReturnTo.Battlefield { UnderOwnersControl = true },
            "to the battlefield tapped under its owner's control" => new ReturnTo.Battlefield(Tapped: true) { UnderOwnersControl = true },
            _ => null,
        };
        return to is null ? null : new EffectDef.ReturnFromGraveyard(new Affected.ArrivedAfterDeparture(saysIt), to);
    }

    private static string? RenderArrival(Affected.ArrivedAfterDeparture card, ReturnTo to) =>
        to is ReturnTo.LibraryTop ? "put that card on top of your library" : (card.SaysIt ? "return it " : "return that card ")
            + (to switch
            {
                ReturnTo.Hand => "to its owner's hand",
                ReturnTo.Battlefield { UnderOwnersControl: true, Tapped: true } => "to the battlefield tapped under its owner's control",
                ReturnTo.Battlefield { UnderOwnersControl: true } => "to the battlefield under its owner's control",
                _ => "to the battlefield under your control",
            });

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.ArrivedAfterDeparture card, To: var to, MayReturn: false }
            ? RenderArrival(card, to)
        : effect is EffectDef.ReturnFromGraveyard { Who: Affected.GraveyardSource, To: ReturnTo.Hand, MayReturn: false }
            ? ReturnSource
            : effect is EffectDef.ReturnFromGraveyard { MayReturn: true } back
                ? May + renderer.Render(NodeKind.Effect, back with { MayReturn = false })
                : null;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is not EffectDef.ReturnFromGraveyard { Who: Affected.DepartedSource or Affected.ArrivedAfterDeparture };
}
