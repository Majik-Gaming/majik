using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

// The C# of the frame, for a generated definition (#6076): each term is spelled or the whole frame is not written.
public sealed partial class TriggeredLineFamily : IAbilitySourceWriter
{
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef frame && IsOwn(frame) ? Write(frame, cardName) : null;

    // The frames this family defines are the ones its own line reads back to, and no other: an older family's frame names
    // the source by no word, so its line is not one the grammar reads.
    private static bool IsOwn(TriggeredAbilityDef frame)
    {
        // A linked exile (CR 607.2a) is written as the line reads it, and marked.
        frame = ExileLinkage.Unlinked(frame);
        if (SelfTokenActionsFamily.OwnsEntry(frame) || ArtifactEntryDestroyPermanentFamily.Owns(frame)
            || frame.Effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 2 } } && !IsFixedSelfCreatureToken(frame)
                && TriggeredLinePartition.OwnerOf(frame) is null)
            return false;
        if (frame.When is TriggerDef.AttacksSelf { While: not null } && !IsQualifiedAttackStun(frame)
            && !WatchedEventPartition.Matches(frame)) return false;
        try
        {
            var registered = TriggeredLinePartition.OwnerOf(frame);
            if (registered is null && frame.Effect is EffectDef.Modal or EffectDef.Goad { Who: Affected.Target })
                return false;
            var canWrite = registered is not null ? registered.Accepts(frame)
                : !(frame.Optional || IsSelfCounters(frame) || frame.If is ConditionDef.CreaturesYouControlTotalPower
                    || frame.When is TriggerDef.SpellCast or TriggerDef.BecomesTarget or TriggerDef.ObjectAttacks
                        or TriggerDef.YourCreatureSubtypeHitsAPlayer or TriggerDef.ObjectHitsAPlayer
                    || frame is { When: TriggerDef.EntersSelf, If: not null }
                    || frame.Effect is EffectDef.ExileTopForPlay
                        or EffectDef.DealDamage { Dealer: not null }
                        or EffectDef.Destroy { Who: Affected.Target } or EffectDef.Exile { Who: Affected.Target }
                        or EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness }
                    || frame.If is not null && frame.Effect is EffectDef.CreateCreatureTokens) || ProvedBefore(frame);
            if (!canWrite) return false;
            // CR 201.5: a named source in the condition can supply the instruction's "it".
            var printed = Render(frame);
            var self = frame.If switch
            {
                ConditionDef.SourceTapState(var source, _) => source.PrintedReference,
                ConditionDef.SelfHasFewerCounters { PrintedReference: not "it" } threshold => threshold.PrintedReference,
                _ => SelfOfFrame(frame),
            };
            var host = HostFor(printed, self, KickerSource(frame)?.LinkedCardName,
                readsCastX: ReturnFromGraveyardRow.ReadsCastX(frame));
            return FrameOf(printed, host) == frame;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    // CR 201.5: the event, else the instruction, else a target limit names the source.
    internal static string? SelfOfFrame(TriggeredAbilityDef frame) =>
        (TriggerProduct.WatchedOnly(frame.When) is { } row
            ? row.PrintedReference(frame.When) ?? frame.Effect.SelfWords
            : LegacySelf(frame))
        ?? frame.Targets.Select(target => target.Filter.SelfWords).FirstOrDefault(words => words is not null);

    private static string? LegacySelf(TriggeredAbilityDef frame) => frame.When switch
    {
        TriggerDef.EntersSelf t => t.PrintedReference,
        TriggerDef.EntersSelfDuringStep t => t.PrintedReference,
        TriggerDef.DiesSelf t => t.PrintedReference,
        TriggerDef.LeavesSelf t => t.PrintedReference,
        TriggerDef.AttacksSelf t => t.PrintedReference,
        TriggerDef.DamageReceivedSelf t => t.PrintedReference,
        TriggerDef.SelfCounterState t => t.PrintedReference,
        TriggerDef.EntersOrDiesSelf t => t.PrintedReference,
        TriggerDef.EntersOrAttacksSelf t => t.PrintedReference,
        TriggerDef.AttacksOrBlocksSelf t => t.PrintedReference,
        TriggerDef.CombatDamageSelf t => t.PrintedReference,
        TriggerDef.ObjectEnters { PrintedReference: { } reference } => reference,
        TriggerDef.ObjectLeaves { PrintedReference: { } reference } => reference,
        _ => frame.When.PrintedSourceReference ?? frame.Effect.SelfWords,
    };

    private static AbilitySourceCall? Write(TriggeredAbilityDef frame, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    /// <param name="targetedModes">The modes of a modal effect name their own targets (CR 700.2c), for a family whose
    /// games announce them.</param>
    internal static string? SourceOf(TriggeredAbilityDef frame, DefinitionSourceWriter writer, bool targetedModes = false)
    {
        if (!TriggerProduct.HasCompatibleAmount(frame) || Trigger(frame.When, writer) is not { } when) return null;
        var effect = frame.NamesTriggeringCast ? frame.Effect.SourceInCastTrigger(writer)
            : frame.Effect is EffectDef.Modal modal && (targetedModes || frame.EachModeOncePerTurn)
                ? modal.TargetedSourceIn(writer) : frame.Effect.SourceIn(writer);
        if (effect is null) return null;

        var targets = new List<string>(frame.Targets.Count);
        foreach (var target in frame.Targets)
        {
            if (TargetSpecSource.TryWrite(target, writer, frame.Effect, targets.Count) is not { } source) return null;
            targets.Add(source);
            if (source.Contains("ZoneType.", StringComparison.Ordinal)) writer.Namespaces.Add("Majik.Core.Zones");
        }
        if (targets.Count > 0)
            writer.Namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.CardText.Families"]);

        var rest = targets.Count == 0 ? "" : $",\n            Seq.Of({string.Join(", ", targets)})";
        var slots = new List<string>(2);
        if (frame.Word is not null) slots.Add($"Word = {DefinitionLiterals.Literal(frame.Word)}");
        if (frame.If is { } intervening)
        {
            if (writer.Condition(intervening) is not { } condition) return null;
            slots.Add($"If = {condition}");
        }
        if (frame.Optional) slots.Add("Optional = true");
        if (frame.EachModeOncePerTurn) slots.Add("EachModeOncePerTurn = true");
        if (frame.OnceEachTurn) slots.Add("OnceEachTurn = true");
        if (frame.FunctionsIn != ZoneType.Battlefield)
            slots.Add(writer.Using("Majik.Core.Zones", $"FunctionsIn = ZoneType.{frame.FunctionsIn}"));
        var word = slots.Count == 0 ? "" : $"\n        {{ {string.Join(", ", slots)} }}";
        return $"new TriggeredAbilityDef({when},\n            {effect}{rest}){word}";
    }

    private static string? ObjectEnters(TriggerDef.ObjectEnters t, DefinitionSourceWriter writer)
    {
        if (writer.Filter(t.What) is not { } what) return null;
        var flags = new List<string>(5);
        if (t.Another) flags.Add("Another: true");
        if (t.OrSelf) flags.Add("OrSelf: true");
        if (t.OneOrMore) flags.Add("OneOrMore: true");
        if (t.PrintedReference is not null) flags.Add($"PrintedReference: {writer.Self(t.PrintedReference)}");
        if (t.Under) flags.Add("Under: true");
        var init = new List<string>(2);
        if (t.SaysWhen) init.Add("SaysWhen = true");
        if (t.NotPutWithThisAbility) init.Add("NotPutWithThisAbility = true");
        var wording = init.Count == 0 ? "" : $" {{ {string.Join(", ", init)} }}";
        return $"new TriggerDef.ObjectEnters(TriggerPlayer.{t.Whose}, {what}{string.Concat(flags.Select(flag => ", " + flag))}){wording}";
    }

    private static string? ObjectLeaves(TriggerDef.ObjectLeaves t, DefinitionSourceWriter writer)
    {
        if (writer.Filter(t.What) is not { } what) return null;
        var flags = new List<string>(4);
        if (t.Another) flags.Add("Another: true");
        if (t.OrSelf) flags.Add("OrSelf: true");
        if (t.OneOrMore) flags.Add("OneOrMore: true");
        if (t.PrintedReference is not null) flags.Add($"PrintedReference: {writer.Self(t.PrintedReference)}");
        var init = new List<string>(2);
        if (t.Host is { } host) init.Add($"Host = new Affected.AttachedHost(Attachment.{host.Attachment})");
        if (t.GraveyardOf is { } whose) init.Add($"GraveyardOf = TriggerPlayer.{whose}");
        if (t.WatchFromBattlefield) init.Add("WatchFromBattlefield = true");
        if (t.SaysWhen) init.Add("SaysWhen = true");
        var wording = init.Count == 0 ? "" : $" {{ {string.Join(", ", init)} }}";
        return $"new TriggerDef.ObjectLeaves(TriggerPlayer.{t.Whose}, {what}, DepartureEvent.{t.To}{string.Concat(flags.Select(flag => ", " + flag))}){wording}";
    }

    private static string LongForm(bool said) => said ? " { SaysPutIntoAGraveyard = true }" : "";

    private static string? Trigger(TriggerDef when, DefinitionSourceWriter writer) =>
        TriggerProduct.WatchedOnly(when) is { } row ? row.SourceIn(when, writer)
            : TriggerProduct.EventOf(when)?.SourceIn(when, writer) ?? LegacyTrigger(when, writer);

    private static string? LegacyTrigger(TriggerDef when, DefinitionSourceWriter writer) => when switch
    {
        TriggerDef.ObjectLeaves t => ObjectLeaves(t, writer),
        TriggerDef.EntersSelf t => $"new TriggerDef.EntersSelf({writer.Self(t.PrintedReference)}{(t.Untapped ? ", Untapped: true" : "")})",
        TriggerDef.EntersSelfDuringStep t => writer.Using("Majik.Core.StateMachine",
            $"new TriggerDef.EntersSelfDuringStep(StepStateType.{t.Step}, {writer.Self(t.PrintedReference)})"),
        TriggerDef.DiesSelf t => $"new TriggerDef.DiesSelf({writer.Self(t.PrintedReference)})" + LongForm(t.SaysPutIntoAGraveyard),
        TriggerDef.LeavesSelf t => $"new TriggerDef.LeavesSelf({writer.Self(t.PrintedReference)})",
        TriggerDef.DamageReceivedSelf t => $"new TriggerDef.DamageReceivedSelf({writer.Self(t.PrintedReference)}{(t.CombatOnly ? ", CombatOnly: true" : "")})",
        TriggerDef.AttacksSelf { While: null } t => $"new TriggerDef.AttacksSelf({writer.Self(t.PrintedReference)})"
            + (t.SaysWhen ? " { SaysWhen = true }" : ""),
        TriggerDef.AttacksSelf t => writer.Condition(t.While!) is { } qualification
            ? $"new TriggerDef.AttacksSelf({writer.Self(t.PrintedReference)}) {{ While = {qualification} }}" : null,
        TriggerDef.ObjectAttacks t => ObjectAttackRow.Write(t, writer),
        TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true } => "new TriggerDef.PlayerAttacks { AgainstEnchantedPlayer = true }",
        TriggerDef.PlayerAttacks { ByOpponent: true } => "new TriggerDef.PlayerAttacks { ByOpponent = true }",
        TriggerDef.PlayerAttacks t when t == PlayerAttacksTriggerFamily.GoadedDeclaration =>
            "new TriggerDef.PlayerAttacks { ByAnyPlayer = true, Goaded = true }",
        TriggerDef.PlayerAttacks { With: null, While: { } condition } =>
            writer.Condition(condition) is { } whileAttack ? $"new TriggerDef.PlayerAttacks {{ While = {whileAttack} }}" : null,
        TriggerDef.PlayerAttacks { With: null } => "new TriggerDef.PlayerAttacks()",
        TriggerDef.PlayerAttacks t => writer.Filter(t.With!) is { } counted
            ? $"new TriggerDef.PlayerAttacks({counted}" + (t.AtLeast == 1 ? "" : $", {t.AtLeast}")
                + (t.ByCreatures ? ", ByCreatures: true)" : ")") + (t.ByAnyPlayer ? " { ByAnyPlayer = true }" : "") : null,
        TriggerDef.EntersOrDiesSelf t => $"new TriggerDef.EntersOrDiesSelf({writer.Self(t.PrintedReference)})"
            + LongForm(t.SaysPutIntoAGraveyard),
        TriggerDef.EntersOrAttacksSelf t => $"new TriggerDef.EntersOrAttacksSelf({writer.Self(t.PrintedReference)})",
        TriggerDef.AttacksOrBlocksSelf { Host: { } host } => host.SourceIn(writer) is { } writtenHost
            ? $"new TriggerDef.AttacksOrBlocksSelf() {{ SaysWhen = true, Host = {writtenHost} }}" : null,
        TriggerDef.AttacksOrBlocksSelf { While: { } condition } t => writer.Condition(condition) is { } whileSelf
            ? $"new TriggerDef.AttacksOrBlocksSelf({writer.Self(t.PrintedReference)}) {{ While = {whileSelf} }}" : null,
        TriggerDef.AttacksOrBlocksSelf t => $"new TriggerDef.AttacksOrBlocksSelf({writer.Self(t.PrintedReference)})"
            + (t.OnlyBlocks ? " { SaysWhen = true, OnlyBlocks = true }" : t.SaysWhen ? " { SaysWhen = true }" : ""),
        TriggerDef.ObjectEnters { IsLandfall: true, Under: false, SaysWhen: false, NotPutWithThisAbility: false } => "TriggerDef.ObjectEnters.Landfall",
        TriggerDef.ObjectEnters t => ObjectEnters(t, writer),
        TriggerDef.CombatDamageSelf t => $"new TriggerDef.CombatDamageSelf(TriggerPlayer.{t.To}"
            + (t.PrintedReference is null ? ")" : $", {writer.Self(t.PrintedReference)})"),
        TriggerDef.AttachedCreatureHitsAPlayer t => $"new TriggerDef.AttachedCreatureHitsAPlayer(Attachment.{t.Attachment}"
            + (t is { Damage: DealtDamage.Combat, Damaged: TriggerPlayer.APlayer }
                ? "" : $", DealtDamage.{t.Damage}, TriggerPlayer.{t.Damaged}")
            + (t.Recipient == CombatHitRecipient.Player ? ")" : $", recipient: CombatHitRecipient.{t.Recipient})"),
        TriggerDef.YourCreatureSubtypeHitsAPlayer t => writer.Using("Majik.Core.Cards.Types",
            $"new TriggerDef.YourCreatureSubtypeHitsAPlayer(CardSubtype.{t.Subtype})"),
        TriggerDef.YourCreatureSubtypeGroupHitsAPlayer t => writer.Using("Majik.Core.Cards.Types",
            $"new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.{t.Subtype}"
            + (t.To == TriggerPlayer.APlayer ? ")" : $", TriggerPlayer.{t.To})")),
        TriggerDef.YourCreaturesHitAPlayer t => writer.Filter(t.Creatures) is { } filter
            ? $"new TriggerDef.YourCreaturesHitAPlayer({filter}{(t.To == TriggerPlayer.APlayer ? "" : ", TriggerPlayer.AnOpponent")})" : null,
        TriggerDef.ObjectHitsAPlayer t => writer.Filter(t.What) is { } filter
            ? $"new TriggerDef.ObjectHitsAPlayer({filter}{(t.To == TriggerPlayer.APlayer ? "" : $", TriggerPlayer.{t.To}")}"
                + $"{(t.Whose is { } whose ? $", Whose: TriggerPlayer.{whose}" : "")}"
                + $"{(t.Another ? ", Another: true" : "")}{(t.Recipient == CombatHitRecipient.Player ? "" : $", Recipient: CombatHitRecipient.{t.Recipient}")}"
                + $"{(t.IncludesSource ? ", IncludesSource: true" : "")})" : null,
        TriggerDef.EachCombat => "new TriggerDef.EachCombat()",
        TriggerDef.EachUpkeep upkeep => upkeep.NamesEachPlayer
            ? "new TriggerDef.EachUpkeep(NamesEachPlayer: true)" : "new TriggerDef.EachUpkeep()",
        TriggerDef.SelfCounterState t => writer.Using("Majik.Core.Counters",
            $"new TriggerDef.SelfCounterState({PutCountersEffectFamily.SourceOf(t.Counter)}, {t.AtLeast}, {writer.Self(t.PrintedReference)})"
            + (t.SaysHas ? " { SaysHas = true }" : "")),
        TriggerDef.YourStep t => writer.Using("Majik.Core.StateMachine", $"new TriggerDef.YourStep(StepStateType.{t.Step})"),
        TriggerDef.YourMainPhase => "new TriggerDef.YourMainPhase()",
        TriggerDef.Expend t => $"new TriggerDef.Expend({t.Threshold})",
        TriggerDef.BecomesTarget t => writer.Filter(t.What) is { } what ? $"new TriggerDef.BecomesTarget({what})" : null,
        TriggerDef.SpellCastFromHand => "new TriggerDef.SpellCastFromHand()",
        TriggerDef.SpellCastOfChosenCreatureType => "new TriggerDef.SpellCastOfChosenCreatureType()",
        TriggerDef.SpellCastOrCopied copied => SpellCostReductionFamily.SourceOf(copied.Spell, writer.Namespaces) is { } copiedFilter
            ? $"new TriggerDef.SpellCastOrCopied({copiedFilter})" : null,
        TriggerDef.SpellCast cast => SpellCastTriggerFamily.SourceOf(cast, writer),
        _ => null,
    };
}
