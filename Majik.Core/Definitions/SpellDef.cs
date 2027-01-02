using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// The spell ability of an instant or a sorcery (CR 113.3a): the targets it names and what
/// it does as it resolves. A modal spell's effect is an <see cref="EffectDef.Modal"/>, whose
/// modes hold their own targets (CR 700.2c); its own targets are then empty. It stays a plain
/// record on <see cref="FaceDef.Spell"/> and becomes the engine's
/// <see cref="SpellDefinition"/>, so the cast goes through the one existing path.
/// </summary>
public sealed record SpellDef : IDefinitionData
{
    public SpellDef(Seq<TargetSpec> targets, EffectDef effect, SpellDef? kicked = null,
        KickedWording wording = KickedWording.Extra) : this(targets, effect, kicked, wording, OptionalPriceKind.Kicker)
    {
    }

    public SpellDef(Seq<TargetSpec> targets, EffectDef effect, SpellDef? kicked,
        KickedWording wording, OptionalPriceKind paidKind)
    {
        ArgumentNullException.ThrowIfNull(effect);
        DefinitionTargets.RefuseRuntimeBound(targets, effect);
        if (effect is EffectDef.Modal && targets.Count > 0)
            throw new ArgumentException("A modal spell's targets belong to its modes (CR 700.2c).", nameof(targets));
        if (EffectDef.DividedAmongTargets.In(effect) is { TargetSlot: var slot }
            && (slot < 0 || slot >= targets.Count || targets[slot].Min != 0))
            throw new ArgumentException("An announced division requires an optional target slot (CR 601.2d).", nameof(targets));
        if (kicked is { Kicked: not null })
            throw new ArgumentException("A kicked spell has no kicked spell of its own.", nameof(kicked));
        if (kicked is null && (wording != KickedWording.Extra || paidKind != OptionalPriceKind.Kicker))
            throw new ArgumentException("Only a spell with a kicked form has a wording for it.", nameof(wording));
        Targets = targets;
        Effect = effect;
        Kicked = kicked;
        Wording = wording;
        PaidKind = paidKind;
    }

    /// <summary>The form taken when the spell's linked optional price is paid. Selected during cast announcement,
    /// with its own targets and effect (CR 601.2b–c, 702.33g, 702.166b).</summary>
    public SpellDef? Kicked { get; }

    internal bool ReadsAnnouncedX
    {
        get
        {
            if (Effect.ReadsAnnouncedX) return true;
            for (var slot = 0; slot < Targets.Count; slot++)
                if (Targets[slot] is { CountIsX: true } or { Filter.ReadsAnnouncedX: true }
                    || Targets[slot].MaximumQuantity == QuantityDef.AnnouncedX) return true;
            return false;
        }
    }

    /// <summary>How the card prints the kicked part. Printed words only.</summary>
    public KickedWording Wording { get; }

    [Metadata.DefinitionConstructor]
    private static SpellDef FromDefinition(EffectDef effect, Seq<TargetSpec> targets = default, SpellDef? kicked = null,
        KickedWording wording = KickedWording.Extra, OptionalPriceKind paidKind = OptionalPriceKind.Kicker) =>
        new(targets, effect, kicked, wording, paidKind);

    /// <summary>The announced price that selects <see cref="Kicked"/>.</summary>
    public OptionalPriceKind PaidKind { get; }

    public Seq<TargetSpec> Targets { get; }

    public EffectDef Effect { get; }

    internal EffectDef EffectFor(Spells.Spell spell) =>
        Kicked is { } paid && Costs.LinkedCastChoice.WasPaid(spell, PaidKind) ? paid.Effect : Effect;

    /// <summary>The spell the engine casts, for <paramref name="card"/> printed with
    /// <paramref name="printed"/>.</summary>
    internal SpellDefinition ToSpellDefinition(ICard card, PrintedFace printed) =>
        ToSpellDefinition(card, printed.Name, printed.ManaCost);

    internal SpellDefinition ToSpellDefinition(ICard? card, string name, string? manaCost, Player? builtFor = null)
    {
        var printed = Printed(card, name, manaCost, builtFor, announcedVariant: Kicked is not null);
        return Kicked is { } kicked
            ? printed with { PaidKind = PaidKind, Kicked = kicked.Printed(card, name, manaCost, builtFor, announcedVariant: true) }
            : printed;
    }

    private SpellDefinition Printed(ICard? card, string name, string? manaCost, Player? builtFor, bool announcedVariant)
    {
        var effect = Effect;
        // What was chosen as the spell was cast (CR 601.2b-c, 700.2) is the cast's parameters: the
        // effect reads them through its context, as a template's effect reads them.
        IReadOnlyList<IEffect> Effects(ChosenSpellParams chosen) =>
            [new Effect($"{card?.Name ?? name}: spell", resolution => effect.Resolve(new EffectContext(
                resolution with
                {
                    // A template can also be executed without a stack context.
                    Controller = builtFor is null ? resolution.Controller : resolution.YouOf(builtFor),
                    ChosenTargets = chosen.Targets,
                    ChosenModes = chosen.ModeIndexes ?? (chosen.ModeIndex is { } mode ? [mode] : null),
                    ChosenX = chosen.X,
                    DamageDivision = chosen.DamageDivision,
                },
                card)))];
        var hasX = ManaCost.Parse(manaCost ?? string.Empty).HasX;

        if (effect is not EffectDef.Modal modal)
        {
            var divided = EffectDef.DividedAmongTargets.In(effect);
            return new SpellDefinition(
                Modes: Array.Empty<string>(),
                HasVariableX: hasX,
                // The card alone cannot tell an agent what this slot does, especially on a copy (CR 707.10c).
                TargetRequests: [.. Targets.Select((spec, slot) => divided?.TargetSlot == slot
                    ? TargetRequest.For(spec, divided)
                    : announcedVariant || spec.EachOpponent
                        || spec.Rules is { DistinctFromRequest: not null } or { ControlledByRequest: not null }
                        || Targets.Count == 2 && effect is EffectDef.Instructions joined && JoinedTargetWorth.Reads(joined)
                        || effect is EffectDef.InsteadIf { Usually: EffectDef.DealDamageTogether }
                        || effect is EffectDef.DealDamage { Dealer: Affected.Target, Amount: QuantityDef.TargetPower }
                        || effect is EffectDef.Fight or EffectDef.PutIntoLibrary or EffectDef.WhereX { AmountPlacement: not null }
                        || HasGraveyardExile(effect)
                        || TokenCopyPolicy.Judges(effect)
                        || SpellCopyPolicy.Of(effect, slot) is not null || DoubleCountersPolicy.At(effect, slot) is not null
                        ? TargetRequest.For(spec, effect)
                        // A step of ordered instructions: the prompt and the bots read that step (CR 608.2c).
                        : TargetRequest.For(spec, effect.Intent).WithCountedDamagePrompt(spec, effect.CountedDamageAt(slot)))],
                EffectFactory: Effects,
                DamageDivision: divided is { Amount: QuantityDef.Fixed }
                    ? divided.Division with { ValidateOnSubmit = true } : divided?.Division)
                { Effect = effect, WouldChangeSomething = effect.WouldChangeSpell };
        }

        // CR 700.2 — mode m's requests carry its index; the cast lays the slots out mode by mode.
        // A request is optional until its mode is chosen, then it has its printed minimum.
        var requests = new List<TargetRequest>();
        for (var mode = 0; mode < modal.Modes.Count; mode++)
        {
            var option = modal.Modes[mode];
            for (var slot = 0; slot < option.Targets.Count; slot++)
            {
                var spec = option.Targets[slot];
                var prompt = CardText.Families.CountedTurnChangeFamily.TargetWords(option.Effect, spec);
                requests.Add((TargetRequest.For(
                    spec with { Min = 0, Description = prompt ?? spec.Description }, option.Effect.Intent,
                    printedMinTargets: spec.Min, modeIndex: mode)
                    with { Effect = PromptEffect(option.Effect) ?? DoubleCountersPolicy.At(option.Effect, slot) })
                    .WithCountedDamagePrompt(spec));
            }
        }
        return new SpellDefinition(
            Modes: [.. modal.Modes.Select(mode => mode.Text)],
            HasVariableX: hasX,
            TargetRequests: requests,
            EffectFactory: Effects,
            ModeIntents: [.. modal.Modes.Select(mode => mode.Effect.Intent)],
            MinModes: modal.Min,
            MaxModes: modal.Max)
            { ModeLimit = modal.Limit, Effect = modal, WouldChangeSomething = modal.WouldChangeSpell };
    }

    private static bool HasGraveyardExile(EffectDef effect) => effect is EffectDef.ExileFromGraveyards
        || effect is EffectDef.Instructions sequence && sequence.Steps.Any(step => step is EffectDef.ExileFromGraveyards);

    private static EffectDef? PromptEffect(EffectDef effect) =>
        effect is EffectDef.Fight or EffectDef.PutIntoLibrary or EffectDef.WhereX { AmountPlacement: not null }
            || TokenCopyPolicy.Judges(effect) || HasGraveyardExile(effect) ? effect : null;
}

/// <summary>The printed form of a spell's kicked part.</summary>
public enum KickedWording
{
    /// <summary>"B. If this spell was kicked, K.": K is done after B.</summary>
    Extra,

    /// <summary>"B. If this spell was kicked, instead K.": K replaces B (CR 608.2c).</summary>
    InsteadBefore,

    /// <summary>"B. If this spell was kicked, K instead.": K replaces B.</summary>
    InsteadAfter,
}
