using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A printed line that is one triggered frame (CR 603.1): the line family of <see cref="TriggeredFrameFamily"/>, proved
/// once for each trigger record and checked card by card. The frame is the whole reading; a line another whole-line family
/// reads stays that family's, so no line has two readers.
/// </summary>
/// <remarks>
/// The citation is "partition;line": the line is the one the frame renders, never the one it was read from, with the words
/// that name the source replaced by the mark (CR 201.5) and each comma written "^", since a record's proofs are separated
/// by commas. The words themselves are <see cref="LineReading.Self"/>. A line that names its source two ways is not read.
/// </remarks>
public sealed partial class TriggeredLineFamily : WholeLineFamily, IReadsExiled
{
    public const string FamilyName = "triggered";

    // The instruction says whether it reads the linked cards, so a new row needs nothing here (CR 607.2a).
    bool IReadsExiled.ReadsExiled(LineReading reading) => Frame(reading) is { Effect.ReadsExiled: true };

    internal const string Enters = "enters";
    internal const string Dies = "dies";
    internal const string Attacks = "attacks";
    internal const string QualifiedAttackStun = "qualified-attack-stun";
    internal const string EntersOrDies = "enters-or-dies";
    internal const string EntersOrAttacks = "enters-or-attacks";
    internal const string LandEnters = "land-enters";
    internal const string ObjectEntersYours = "object-enters-yours";
    internal const string ObjectEntersAny = "object-enters-any";
    internal const string ObjectEntersOpponents = "object-enters-opponents";
    internal const string ObjectEntersOrSelf = "object-enters-or-self";
    internal const string EntryToughnessLife = "entry-toughness-life";
    internal const string EntryGoldCounter = "entry-gold-counter";
    internal const string ObjectEntersBatch = "object-enters-batch";
    internal const string CombatDamage = "combat-damage";
    internal const string DamageReceivedDraw = "damage-received-draw";
    internal const string CreaturesHit = "your-creatures-hit";
    internal const string SubtypeCombatHitDraw = "subtype-combat-hit-draw";
    internal const string Step = "your-step";
    internal const string EachCombatDouble = "each-combat-double";
    internal const string UpkeepExilePlay = "upkeep-exile-play";
    internal const string Expend = "expend";
    internal const string ExpendOpponentDamage = "expend-opponent-damage";
    internal const string FilteredCastOpponentDamage = "filtered-cast-opponent-damage";
    internal const string SpellCastDraw = "spell-cast-draw";
    internal const string SpellCastPower = "spell-cast-power";
    internal const string CreatureCastPump = "creature-cast-pump";
    internal const string OpponentCastCounter = "opponent-cast-counter";
    internal const string PlayerCastCounter = "player-cast-counter";
    internal const string MandatoryPlayerCastCounter = "player-cast-counter-mandatory";

    // CR 603.4: draws gated on a creature's power have separate proof cells for upkeep and self-entry (#6301).
    internal const string StepIf = Step + "+if-battlefield";
    internal const string EntersIf = Enters + "+if-battlefield";
    internal const string UpkeepLandTokens = "upkeep-land-threshold-tokens";
    internal const string OptionalEntersYours = ObjectEntersYours + "+optional";
    internal const string OptionalEntersAny = ObjectEntersAny + "+optional";

    private static readonly Type DrawType = typeof(EffectDef.Draw);
    private static readonly Type LifeType = typeof(EffectDef.GainLife);
    private static readonly Type KeywordsType = typeof(EffectDef.GrantKeywords);
    private static readonly Type PtType = typeof(EffectDef.ModifyPt);
    private static readonly Type CountersType = typeof(EffectDef.PutCounters);
    private static readonly Type RestrictionType = typeof(EffectDef.RestrictCombat);
    private static readonly Type NoDefenderType = typeof(EffectDef.AttackAsThoughNoDefender);
    private static readonly Type SequenceType = typeof(EffectDef.Sequence);

    private static readonly string[] Proved =
    [
        Enters, Dies, Attacks, EntersOrAttacks, LandEnters,
        ObjectEntersYours, ObjectEntersAny, ObjectEntersOrSelf, Step, CombatDamage,
        Expend, StepIf, EntersIf, UpkeepLandTokens, SpellCastDraw, SpellCastPower, OptionalEntersYours, OptionalEntersAny,
        OpponentCastCounter, PlayerCastCounter, CreatureCastPump,
        UpkeepExilePlay, EntryToughnessLife, MandatoryPlayerCastCounter, QualifiedAttackStun,
        EachCombatDouble, EntryGoldCounter, DamageReceivedDraw, ExpendOpponentDamage,
        SubtypeCombatHitDraw, FilteredCastOpponentDamage,
    ];

    // The partitions of ObjectEnters that no line of the pool reads yet (an effect after its comma that is a node): they have a
    // partition, and no games until a line needs them, so no line of them is claimed (#6546).

    // The recurring player-hit proof and the expend proof (CR 700.14) cover fixed +1/+1 counters on the bearer (CR 510.2,
    // 603.2c, 122.1a).
    // FROZEN (#352971238): no pair of event and instruction is added here. A new one is a row of the product
    // (TriggerProduct), which takes what this rule does not prove.
    internal static bool ProvedBefore(TriggeredAbilityDef frame)
    {
        if (frame.When is TriggerDef.EachUpkeep) return false;
        if (frame.When is TriggerDef.EachCombat || frame.Effect is EffectDef.DoublePowerAndToughness)
            return IsEachCombatDouble(frame);
        if (frame.When is TriggerDef.AttacksSelf { While: not null }) return IsQualifiedAttackStun(frame);
        if (frame.When is TriggerDef.DamageReceivedSelf) return IsDamageReceivedDraw(frame);
        if (frame.When is TriggerDef.ObjectAttacks) return false;
        // CR 707.10: only the trigger product's pairs play a copy.
        if (frame.When is TriggerDef.SpellCastOrCopied) return false;
        // Rows with their own routing and casts with an ordinal or announced target test use the trigger product.
        if (TriggerProduct.WatchedOnly(frame.When) is not null || frame.When is TriggerDef.SpellCast { RoutesByProduct: true })
            return false;
        if (frame.Effect is EffectDef.ExileTopForPlay)
            return frame is
            {
                When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
                Effect: EffectDef.ExileTopForPlay
                {
                    Count: QuantityDef.Fixed { Value: 1 }, Expiry: ExilePlayExpiry.EndOfTurn,
                    Words: { Pronoun: false, DurationElsewhere: false },
                },
                If: null, Optional: false, Word: null, Targets.Count: 0,
            };

        if (frame.Effect is EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness })
            return IsEntryToughnessLife(frame);

        if (frame.When is TriggerDef.SpellCast { IsNoncreatureOrDragon: true })
            return IsFilteredCastOpponentDamage(frame);
        if (FixedOpponentDamage.HasShape(frame.Effect))
            return IsExpendOpponentDamage(frame);

        if (frame.Effect is EffectDef.PutCounters gold && gold.Counter == CounterType.Gold)
            return IsEntryGoldCounter(frame);

        if (frame.Optional) return frame.OptionalCastCounters is not null || IsOptionalEntryDraw(frame);
        if (frame.If is not null) return IsUpkeepDrawWithPowerThreshold(frame)
            || IsSelfEntryDrawWithPowerThreshold(frame) || IsUpkeepTokenWithLandThreshold(frame);
        if (frame.Effect is EffectDef.DealDamage { Dealer: not null }) return false;

        if (frame.When is TriggerDef.YourCreatureSubtypeHitsAPlayer) return IsSubtypeCombatHitDraw(frame);

        if (frame.When is TriggerDef.SpellCast cast)
            return !cast.IsInstantOrSorcery && (IsSpellCastPower(frame)
                || IsCreatureCastPump(frame)
                || IsMandatoryPlayerCastCounter(frame)
                || cast.Who == TriggerPlayer.You && cast.IsOlderDrawFilter
                    && frame is { Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } }, Targets.Count: 0, Word: null });

        if (frame.Effect is EffectDef.CreateCreatureTokens tokens)
            return IsFixedSelfCreatureToken(frame)
                || CreatureTokenEffectFamily.IsFixedSingle(tokens) && IsCreatureTokenEntry(frame);

        // What is left is the pairs the records of 2026-12-23 carry, frozen: a pair of types no game played is refused.
        return frame.When is TriggerDef.CombatDamageSelf || IsSelfCounters(frame)
            ? frame is
            {
                When: TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer, PrintedReference: not null } or TriggerDef.Expend,
                Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } } put,
                Targets.Count: 0,
            } && put.Counter == CounterType.PlusOnePlusOne && PutCountersEffectFamily.Number(put.Count, put.Counter.Name) is not null
            : IsFrozenPair(frame);
    }

    /// <summary>The pairs of the older fallback (#352971238): the event's old partition and the type of the effect. CLOSED. A
    /// new pair is a row of the product (<see cref="TriggerProduct"/>), which proves it with games.</summary>
    internal static readonly ImmutableDictionary<string, ImmutableArray<Type>> FrozenPairs =
        new Dictionary<string, ImmutableArray<Type>>(StringComparer.Ordinal)
        {
            [Enters] = [DrawType, KeywordsType, PtType, CountersType, RestrictionType, SequenceType],
            [Dies] = [LifeType, PtType],
            [Attacks] = [DrawType, LifeType, KeywordsType, PtType, CountersType, RestrictionType, SequenceType],
            [EntersOrAttacks] = [KeywordsType, SequenceType],
            [LandEnters] = [NoDefenderType, LifeType, KeywordsType, PtType, CountersType, SequenceType],
            [ObjectEntersYours] = [NoDefenderType, DrawType, LifeType, KeywordsType, PtType, CountersType, RestrictionType, SequenceType],
            [ObjectEntersAny] = [LifeType, PtType, SequenceType],
            [ObjectEntersOrSelf] = [DrawType, LifeType, KeywordsType, PtType, CountersType, RestrictionType, SequenceType],
            [Step] = [DrawType, LifeType, KeywordsType, PtType, CountersType, SequenceType],
            [Expend] = [LifeType, KeywordsType, PtType, SequenceType],
        }.ToImmutableDictionary(StringComparer.Ordinal);

    private static bool IsFrozenPair(TriggeredAbilityDef frame) =>
        // An event its row reserves has no pairs in the older proof.
        TriggerProduct.EventOf(frame.When) is not { ReservesRecords: true }
        // Positive declaration requirements have their own instruction game in the product.
        && frame.Effect is not EffectDef.RestrictCombat { Requirement: not null }
        // Counters on a group are an instruction row of the product.
        && frame.Effect is not EffectDef.PutCounters { Who: Affected.Each }
        && !(CountedTargetCountersRow.FixedBound(frame.Effect, frame.Targets) && WatchedEventPartition.Matches(frame))
        // The one sequence these games play is a pump then a keyword.
        && (frame.Effect is not EffectDef.Sequence sequence
            || sequence is { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] })
        && FrozenPairs.TryGetValue(PartitionOf(frame.When), out var effects) && effects.Contains(frame.Effect.GetType());

    internal static bool IsDamageReceivedDraw(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.DamageReceivedSelf { PrintedReference: "this creature", CombatOnly: false },
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
        Optional: false, If: null, Word: null or "Enrage", Targets.Count: 0,
    };

    internal static bool IsSubtypeCombatHitDraw(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourCreatureSubtypeHitsAPlayer,
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };

    private static bool IsEntryGoldCounter(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon },
            Another: false, OrSelf: false, OneOrMore: false, PrintedReference: null, Under: false,
        },
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: "this artifact" }, Count: 1 } put,
        Optional: false, If: null, Word: null, Targets.Count: 0,
    } && put.Counter == CounterType.Gold;

    private static bool IsExpendOpponentDamage(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.Expend, If: null, Optional: false, Word: null, Targets.Count: 0,
    } && FixedOpponentDamage.HasShape(frame.Effect);

    internal static bool IsFilteredCastOpponentDamage(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, IsNoncreatureOrDragon: true },
        Effect: EffectDef.DealDamage { Amount: QuantityDef.Fixed { Value: 1 }, PrintedSource: "this creature" },
        If: null, Optional: false, Word: null, Targets.Count: 0,
    } && FixedOpponentDamage.HasShape(frame.Effect);

    private static bool IsEachCombatDouble(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EachCombat,
        Effect: EffectDef.DoublePowerAndToughness doublePt,
        If: null, Optional: false, Word: null, Targets.Count: 0,
    } && DoublePowerAndToughnessEffectFamily.IsTeam(doublePt.Who);

    private static bool IsEntryToughnessLife(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Creature },
            Another: true, OrSelf: true, OneOrMore: false, PrintedReference: "this creature", Under: false,
        },
        Effect: EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };

    private static bool IsSpellCastPower(TriggeredAbilityDef frame) =>
        frame is { Optional: false, If: null, Targets.Count: 0, Word: null }
        && CastSpellPowerSequence.CanRead(frame.When) && CastSpellPowerSequence.IsSequence(frame.Effect);

    // CR 603.3d, 608.2b, 514.2: both changes use the same required battlefield target.
    private static bool IsCreatureCastPump(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: CostSpellFilter.Type { Value: CardType.Creature } },
        Optional: false, If: null, Word: null,
        Targets:
        [
            {
                Min: 1, Max: 1, Rules: { NotItsSource: false, DistinctFromRequest: null, ControlledByRequest: null },
                Filter: ZoneSelector
                {
                    Zone: ZoneType.Battlefield,
                    Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.ControlledByYou),
                },
            },
        ],
        Effect: EffectDef.Sequence
        {
            Steps:
            [
                EffectDef.ModifyPt
                {
                    Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
                    Power: QuantityDef.Fixed { Value: > 0 }, Toughness: QuantityDef.Fixed { Value: > 0 },
                } pump,
                EffectDef.GrantKeywords
                {
                    Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
                    Keywords: [{ Name: "Trample", Value: null }],
                } grant,
            ],
        },
    } && pump.Duration == DurationDef.UntilEndOfTurn && grant.Duration == DurationDef.UntilEndOfTurn;

    // CR 601.2i, 603.5. An unfiltered cast by any player places one counter on
    // the triggering permanent without a target or an optional instruction.
    private static bool IsMandatoryPlayerCastCounter(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.APlayer, Spell: null },
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: "this creature" }, Count: 1 } put,
        Optional: false, If: null, Word: null, Targets.Count: 0,
    } && put.Counter == CounterType.PlusOnePlusOne;

    private static bool IsQualifiedAttackStun(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { PrintedReference: "this creature" } attack,
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: "it" }, Count: 1 } stun,
        If: null, Optional: false, Word: null, Targets.Count: 0,
    } && stun.Counter == CounterType.Stun && AttacksSelfTriggerFamily.IsNegativeOtherSubtype(attack.While);

    private static bool IsOptionalEntryDraw(TriggeredAbilityDef frame)
    {
        if (frame is not
            {
                Word: null, If: null, Targets.Count: 0, Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
                When: TriggerDef.ObjectEnters { OrSelf: false, OneOrMore: false, Under: false } entry,
            }) return false;
        return entry switch
        {
            { Whose: TriggerPlayer.You, What: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.PowerCompared { AtLeast: true } or ObjectFilter.Not(ObjectFilter.IsAToken)) } => true,
            { Whose: TriggerPlayer.APlayer, Another: false, What: ObjectFilter.HasCardSubtype(var subtype) } =>
                CreatureTypes.IsCreatureType(subtype),
            _ => false,
        };
    }

    private static bool IsUpkeepDrawWithPowerThreshold(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        If: ConditionDef.YouControl
        {
            Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.PowerCompared { AtLeast: true }),
        },
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed },
        Targets.Count: 0,
    };

    private static bool IsSelfEntryDrawWithPowerThreshold(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf,
        If: ConditionDef.YouControl
        {
            ArticleEach: false,
            Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.PowerCompared { AtLeast: true }),
        },
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
        Targets.Count: 0,
        Word: null,
        Optional: false,
    };

    // CR 603.4: the same land threshold must hold at upkeep and when the ability resolves.
    private static bool IsUpkeepTokenWithLandThreshold(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        If: ConditionDef.YouControlAtLeast { Count: >= 2, Filter: ObjectFilter.HasCardType { Type: CardType.Land } },
        Effect: EffectDef.CreateCreatureTokens tokens,
        Targets.Count: 0, Word: null, Optional: false,
    } && CreatureTokenEffectFamily.IsFixedSingle(tokens);

    // #6546. The token game proves a nontoken creature or creature subtype entering under the controller's control.
    private static bool IsCreatureTokenEntry(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, IsLandfall: false, OrSelf: false, OneOrMore: false, Under: false,
            What: ObjectFilter.And(var noun, ObjectFilter.Not(ObjectFilter.IsAToken)),
        },
        Targets.Count: 0,
    } && (noun is ObjectFilter.HasCardType { Type: CardType.Creature }
        || noun is ObjectFilter.HasCardSubtype(var subtype) && CreatureTypes.IsCreatureType(subtype));

    // CR 603.6a, 603.6c, 700.4: one mandatory instruction on its own entry
    // or death. The same fixed token node supplies the printed characteristics.
    internal static bool IsFixedSelfCreatureToken(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: { } } or TriggerDef.DiesSelf { PrintedReference: { } },
        Effect: EffectDef.CreateCreatureTokens tokens, Targets.Count: 0, If: null, Optional: false, Word: null,
    } && SelfOfFrame(frame) is { } reference
        && (reference == "this creature" || !reference.StartsWith("this ", StringComparison.OrdinalIgnoreCase))
        && CreatureTokenEffectFamily.IsFixedWithOptionalFlying(tokens);

    private static bool IsSelfCounters(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject };

    private const char Comma = ',';
    private const char CitedComma = '^';

    public TriggeredLineFamily() : base(FamilyName, "CR 603.1", "CR 603.2", "CR 603.3", "CR 603.3a", "CR 603.3d", "CR 603.4", "CR 603.5", "CR 608.2b")
    {
        var partitions = Proved.Concat(TriggeredLinePartition.All.SelectMany(partition => partition.Citations)).ToArray();
        if (partitions.Distinct(StringComparer.Ordinal).Count() != partitions.Length)
            throw new InvalidOperationException("A discovered trigger partition duplicates a built-in partition.");
        Info = Info with
        {
            Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6296",
            Partitions = partitions,
            Wordings = ["each opponent", .. TriggeredLinePartition.All.SelectMany(partition => partition.Wordings)],
        };
    }

    // The common miss costs two ordinal comparisons, so the pool and the deck gate do not pay for the grammar.
    internal static bool MayRead(string text) => MayRead(text.AsSpan());

    private static bool MayRead(ReadOnlySpan<char> line) =>
        (line.StartsWith("Wh", StringComparison.Ordinal) || line.StartsWith("At ", StringComparison.Ordinal)
            || line.Contains(" — Wh", StringComparison.Ordinal) || line.Contains(" — At ", StringComparison.Ordinal))
        && line.Contains(", ", StringComparison.Ordinal);

    /// <summary>Whether <see cref="MayRead(string)"/> holds of a line of <paramref name="text"/>. It allocates nothing:
    /// it is asked of every card a game builds.</summary>
    internal static bool MayReadALine(string text)
    {
        var whole = text.AsSpan();
        foreach (var line in whole.Split('\n'))
            if (MayRead(whole[line])) return true;
        return false;
    }

    protected override bool ReadsModalParagraphs => true;

    // CR 716.2b: a face of an adventurer card is read for the partitions proved on one.
    protected override bool ReadsInsetFaces => true;

    protected override bool ClaimsOnInsetFace(LineReading reading) =>
        reading.Parameters.StartsWith(YourEndStepTokenPartition.Name + ";", StringComparison.Ordinal);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = printed.RecordText;
        if (!MayRead(bare) || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || card.Layout is not (null or "normal")) return null;
        if (FrameOf(bare, card) is not { } frame || printed.IsModal != (frame.Effect is EffectDef.Modal)
            || ProofOf(frame) is not { } proof || Render(frame) != WithoutReminderGap(bare)
            || Canonical(bare, card) is not var (line, self)) return null;
        if (proof.CreatureOnly && !LineText.CanBeCreature(card)) return null;
        if (frame.When is TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true }
            && !TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Aura)) return null;
        // Older families keep their lines: this one is asked only about what none of them reads.
        foreach (var family in DefinitionGenerator.Readers)
            if (family.GetType() != typeof(TriggeredLineFamily) && family.Read(card, printed) is not null) return null;
        // The citation must stand for the same line on its own: a word only this card's row gives a meaning is not read.
        var linked = KickerSource(frame)?.LinkedCardName;
        var reading = new LineReading(Name, $"{proof.Name};{line.Replace(Comma, CitedComma)}", self, linked)
        {
            NamedSource = NamedQualityWords.SourceFor(bare, card),
        };
        return Reread(reading, card) is not null ? reading : null;
    }

    internal override string? Refusal(CardEntity card, PrintedLine line) =>
        MayRead(line.RecordText) ? ShareKeywordsRow.Refusal(line.RecordText) : null;

    protected override string? PrintLine(LineReading reading) => Reread(reading)?.Printed;

    // A factory names its registered card to reuse one printed line alongside its hand-built lines.
    internal static Lazy<TriggeredAbilityDef> PrintedFrame(string name, int number) => new(() =>
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(line => line.Number == number));
        return reading is not null && FrameOn(card, reading) is { } frame
            ? frame : throw new InvalidOperationException($"{name}, line {number} has no trigger frame.");
    });

    /// <summary>The frame a reading stands for, or null when it is not one this family reads.</summary>
    internal static TriggeredAbilityDef? Frame(LineReading reading) => Reread(reading)?.Frame;

    /// <summary>Read the frame against the row that supplied its printed ability.</summary>
    internal static TriggeredAbilityDef? FrameOn(CardEntity card, LineReading reading) => Reread(reading, card)?.Frame;

    // The words that name the source are the card's, not the citation's: it is read back off the card's own lines.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
        var matches = PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .OfType<LineReading>().Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => DefineFrame(reading, null);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => DefineFrame(reading, card);

    private static Seq<AbilityDef>? DefineFrame(LineReading reading, CardEntity? card) =>
        Reread(reading, card)?.Frame is { } frame && Write(frame, reading.Self ?? "") is not null ? Seq.Of<AbilityDef>(frame) : null;

    private static (string Printed, TriggeredAbilityDef Frame)? Reread(LineReading reading, CardEntity? card = null)
    {
        if (reading.Family != FamilyName) return null;
        var at = reading.Parameters.IndexOf(';');
        if (at <= 0) return null;
        var line = reading.Parameters[(at + 1)..].Replace(CitedComma, Comma);
        var self = reading.Self;
        if (self is null == line.Contains(SelfReference.Mark, StringComparison.Ordinal) || self == SelfReference.Mark) return null;

        var printed = self is null ? line : Named(line, self);
        var host = HostFor(printed, self, reading.Rest, card);
        if (reading.NamedSource is { } name)
            host = new() { Name = name, TypeLine = host.TypeLine, OracleText = host.OracleText, ManaCost = host.ManaCost };
        return FrameOf(printed, host) is { } frame
            && KickerSource(frame)?.LinkedCardName == reading.Rest
            && ProofOf(frame) is { } proof && Render(frame) == WithoutReminderGap(printed)
            && proof.Name == reading.Parameters[..at] && Canonical(printed, host) == (line, self)
                ? (printed, frame) : null;
    }

    internal static CardEntity HostFor(string printed, string? self, string? linked, CardEntity? card = null, bool readsCastX = false)
    {
        // The linked kicker lives on another printed line of this card (CR 702.33e).
        var host = linked is not null ? card ?? LinkedKickerHost(linked, self, printed)
            : ControlledCreatureGroupCountersRow.HostFor(printed, self, card);
        var castX = readsCastX || (linked is null && printed.Contains(GraveyardTargetPhrase.AnnouncedWords, StringComparison.Ordinal)
            && GraveyardTargetPhrase.DefinitionStart(printed) < 0);
        // Detached citations and writer probes need the attachment named by the printed instruction.
        // CR 201.5. A Licid can name its printed creature type even on a line that runs while it is an Aura.
        var type = self != "this creature" && (printed.Contains(" enchanted creature", StringComparison.OrdinalIgnoreCase)
            || printed.Contains(" enchanted permanent", StringComparison.OrdinalIgnoreCase)) ? "Enchantment — Aura"
            : printed.Contains(" equipped creature", StringComparison.OrdinalIgnoreCase) ? "Artifact — Equipment" : null;
        if (type is null) return castX ? card ?? HostWithCastX(host) : host;
        return card ?? new CardEntity
        {
            Name = host.Name, TypeLine = type, OracleText = host.OracleText, ManaCost = castX ? "{X}" : host.ManaCost,
        };
    }

    // The line splitter keeps the space before reminder text it takes out before the full stop: "you get {E} ." (#6046).
    private static string WithoutReminderGap(string printed) =>
        printed.EndsWith(" .", StringComparison.Ordinal) ? printed[..^2] + "." : printed;

    private static ConditionDef.SourceWasKicked? KickerSource(TriggeredAbilityDef frame) =>
        frame.If as ConditionDef.SourceWasKicked
        ?? (frame.Effect as EffectDef.InsteadIf)?.If as ConditionDef.SourceWasKicked;

    // Detached readings and frames already carry the link (CR 702.33e). Their round trip only needs
    // a single printed kicker on the host. The cost lives in the sibling ability.
    private static CardEntity LinkedKickerHost(string linked, string? self, string printed) => new()
    {
        Name = linked,
        TypeLine = self?.StartsWith("this ", StringComparison.OrdinalIgnoreCase) == true
            ? Host(self).TypeLine : "Legendary Creature",
        OracleText = EmbeddedCardRepository.Shared.GetByName(linked)?.OracleText
            ?? (printed.Contains(" was bargained,", StringComparison.Ordinal) ? "Bargain" : "Kicker {1}"),
    };

    /// <summary>A card that has no more than the words a line calls it: "this land" is a land's, and any other words are
    /// its name (CR 201.5). What a reading is read back on, whatever card it was read from.</summary>
    internal static CardEntity Host(string? self)
    {
        if (LineReadingCache.Current is not { } cache) return NewHost(self);
        if (!cache.Hosts.TryGetValue(self ?? "", out var host)) cache.Hosts[self ?? ""] = host = NewHost(self);
        return host;
    }

    internal static CardEntity HostWithCastX(CardEntity host) =>
        new() { Name = host.Name, TypeLine = host.TypeLine, ManaCost = "{X}" };

    private static CardEntity NewHost(string? self)
    {
        const string This = "this ";
        if (self is null) return new() { Name = "Source", TypeLine = "Creature" };
        if (!self.StartsWith(This, StringComparison.OrdinalIgnoreCase) || self.Length == This.Length)
            return new() { Name = self, TypeLine = "Creature" };
        var noun = self[This.Length..];
        return new() { Name = "Source", TypeLine = char.ToUpperInvariant(noun[0]) + noun[1..] };
    }

    // CR 201.5: "if this permanent is an enchantment, this enchantment becomes ...". The "if" keeps its own words, which
    // are part of the condition and not a second way of naming the source.
    private static (string Line, string? Self)? Canonical(string printed, CardEntity card)
    {
        const string asks = ", if this permanent is ";
        const string held = ", if \uE001 is ";
        if (OneWay(printed, card) is { } plain) return plain;
        return printed.Contains(asks, StringComparison.Ordinal)
            && OneWay(printed.Replace(asks, held, StringComparison.Ordinal), card) is var (line, self)
                ? (line.Replace(held, asks, StringComparison.Ordinal), self) : null;
    }

    // The line with the source's words as the mark, and those words; null when the line has two ways of naming it.
    private static (string Line, string? Self)? OneWay(string printed, CardEntity card)
    {
        // CR 707.9: the name a copy exception states is a value, not a second way of naming the source.
        var stated = printed.IndexOf("its name is ", StringComparison.Ordinal);
        // CR 201.5a: a quote has its own bearer. Its self references are not the outer trigger's.
        var quote = QuotedAbility.OpeningOf(printed);
        var outside = stated < 0 ? quote : quote < 0 ? stated : Math.Min(stated, quote);
        var close = outside >= 0 && outside == quote ? printed.LastIndexOf(printed[quote]) : -1;
        var line = outside < 0 ? SelfReference.Normalise(printed, card)
            : close > quote
                ? SelfReference.Normalise(printed[..quote], card) + printed[quote..(close + 1)]
                    + SelfReference.Normalise(printed[(close + 1)..], card)
                : SelfReference.Normalise(printed[..outside], card) + printed[outside..];
        var at = line.IndexOf(SelfReference.Mark, StringComparison.Ordinal);
        if (at < 0) return line == printed ? (line, null) : null;

        var next = line.IndexOf(SelfReference.Mark, at + 1, StringComparison.Ordinal);
        var tail = line[(at + 1)..(next < 0 ? line.Length : next)];
        var end = tail.Length == 0 ? -1 : printed.IndexOf(tail, at, StringComparison.Ordinal);
        if (end <= at) return null;
        var self = printed[at..end];
        return Named(line, self) == printed ? (line, self) : null;
    }

    // The line with the source's words put back: "this creature" opens a later sentence as "This creature".
    private static string Named(string line, string self)
    {
        if (self.StartsWith("this ", StringComparison.Ordinal))
            line = line.Replace(". " + SelfReference.Mark, ". T" + self[1..], StringComparison.Ordinal);
        return line.Replace(SelfReference.Mark, self, StringComparison.Ordinal);
    }

    private static TriggeredAbilityDef? FrameOf(string line, CardEntity card) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, card, out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    internal static (string Name, bool CreatureOnly)? ProofOf(TriggeredAbilityDef frame)
    {
        if (TriggeredLinePartition.OwnerOf(frame) is { } owner)
            return owner.Accepts(frame) ? (owner.CitationOf(frame), owner.RequiresCreatureFor(frame)) : null;
        if (frame.Effect is EffectDef.Modal || !ProvedBefore(frame)) return null;
        return (PartitionOf(frame), frame.When is TriggerDef.AttacksSelf { While: not null } || IsFixedSelfCreatureToken(frame));
    }

    private static string PartitionOf(TriggeredAbilityDef frame)
    {
        if (IsUpkeepTokenWithLandThreshold(frame)) return UpkeepLandTokens;
        if (frame.Effect is EffectDef.ExileTopForPlay) return UpkeepExilePlay;
        if (IsSpellCastPower(frame)) return SpellCastPower;
        if (IsCreatureCastPump(frame)) return CreatureCastPump;
        if (IsEntryToughnessLife(frame)) return EntryToughnessLife;
        if (IsEntryGoldCounter(frame)) return EntryGoldCounter;
        if (IsExpendOpponentDamage(frame)) return ExpendOpponentDamage;
        if (IsFilteredCastOpponentDamage(frame)) return FilteredCastOpponentDamage;
        if (IsMandatoryPlayerCastCounter(frame)) return MandatoryPlayerCastCounter;
        if (!frame.Optional)
        {
            if (frame.If is null) return PartitionOf(frame.When);
            return frame.When is TriggerDef.EntersSelf ? EntersIf : StepIf;
        }
        return frame.When switch
        {
            TriggerDef.SpellCast { Who: TriggerPlayer.AnOpponent } => OpponentCastCounter,
            TriggerDef.SpellCast { Who: TriggerPlayer.APlayer } => PlayerCastCounter,
            TriggerDef.ObjectEnters { Whose: TriggerPlayer.You } => OptionalEntersYours,
            _ => OptionalEntersAny,
        };
    }

    private static string PartitionOf(TriggerDef when) => TriggerProduct.WatchedOnly(when)?.Id
        ?? (GroupCombatDamageRow.IsGroupedHit(when) ? CreaturesHit : LegacyPartitionOf(when));

    private static string LegacyPartitionOf(TriggerDef when) => when switch
    {
        TriggerDef.EntersSelf => Enters,
        TriggerDef.DiesSelf => Dies,
        TriggerDef.AttacksSelf { While: not null } => QualifiedAttackStun,
        TriggerDef.AttacksSelf => Attacks,
        TriggerDef.ObjectAttacks => WatchedEventPartition.Name,
        // Only the watched-event partition claims a departure; no other effect of one is proved.
        TriggerDef.ObjectLeaves => "object-leaves",
        TriggerDef.PlayerAttacks => "player-attacks",
        TriggerDef.AttacksOrBlocksSelf => "attacks-or-blocks",
        TriggerDef.EntersOrDiesSelf => EntersOrDies,
        TriggerDef.EntersOrAttacksSelf => EntersOrAttacks,
        TriggerDef.ObjectEnters { IsLandfall: true } => LandEnters,
        TriggerDef.ObjectEnters { OneOrMore: true } => ObjectEntersBatch,
        TriggerDef.ObjectEnters { OrSelf: true } => ObjectEntersOrSelf,
        TriggerDef.ObjectEnters { Whose: TriggerPlayer.You } => ObjectEntersYours,
        TriggerDef.ObjectEnters { Whose: TriggerPlayer.AnOpponent } => ObjectEntersOpponents,
        TriggerDef.ObjectEnters => ObjectEntersAny,
        TriggerDef.CombatDamageSelf => CombatDamage,
        TriggerDef.DamageReceivedSelf => DamageReceivedDraw,
        TriggerDef.YourCreatureSubtypeHitsAPlayer => SubtypeCombatHitDraw,
        // Only the product's row claims a watched creature's hit.
        TriggerDef.ObjectHitsAPlayer => "object-hits",
        TriggerDef.YourStep => Step,
        TriggerDef.EachCombat => EachCombatDouble,
        TriggerDef.Expend => Expend,
        TriggerDef.SpellCast => SpellCastDraw,
        // Only the product's row claims a copied spell; no other effect of one is proved.
        TriggerDef.SpellCastOrCopied => "cast-or-copy",
        _ => throw new InvalidOperationException($"{FamilyName} has no partition for {when}."),
    };
}
