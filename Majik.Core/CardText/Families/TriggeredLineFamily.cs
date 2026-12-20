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
public sealed partial class TriggeredLineFamily : WholeLineFamily
{
    public const string FamilyName = "triggered";

    internal const string Enters = "enters";
    internal const string Dies = "dies";
    internal const string Attacks = "attacks";
    internal const string QualifiedAttackStun = "qualified-attack-stun";
    internal const string AttackingSubtypeTokens = "attacking-subtype-tokens";
    internal const string InterveningAttackForm = "intervening-attack-creature-form";
    internal const string EntersOrDies = "enters-or-dies";
    internal const string EntersOrAttacks = "enters-or-attacks";
    internal const string LandEnters = "land-enters";
    internal const string ObjectEntersYours = "object-enters-yours";
    internal const string ObjectEntersAny = "object-enters-any";
    internal const string ObjectEntersOpponents = "object-enters-opponents";
    internal const string ObjectEntersOrSelf = "object-enters-or-self";
    internal const string EntryToughnessLife = "entry-toughness-life";
    internal const string EntryGoldCounter = "entry-gold-counter";
    internal const string EntryBasicLandSearch = "entry-basic-land-search";
    internal const string DragonEntryReturn = "dragon-entry-return";
    internal const string EntryRevealFirstLand = "entry-reveal-first-land";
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
    internal const string BecomesTargetDamage = "becomes-target-damage";

    // CR 603.4: draws gated on a creature's power have separate proof cells for upkeep and self-entry (#6301).
    internal const string StepIf = Step + "+if-battlefield";
    internal const string EntersIf = Enters + "+if-battlefield";
    internal const string UpkeepLandTokens = "upkeep-land-threshold-tokens";
    internal const string OptionalEntersYours = ObjectEntersYours + "+optional";
    internal const string OptionalEntersAny = ObjectEntersAny + "+optional";

    private static readonly string[] Proved =
    [
        Enters, Dies, Attacks, AttackingSubtypeTokens, EntersOrAttacks, LandEnters,
        ObjectEntersYours, ObjectEntersAny, ObjectEntersOrSelf, Step, CombatDamage,
        Expend, StepIf, EntersIf, UpkeepLandTokens, SpellCastDraw, SpellCastPower, OptionalEntersYours, OptionalEntersAny,
        OpponentCastCounter, PlayerCastCounter, CreatureCastPump,
        UpkeepExilePlay, BecomesTargetDamage, EntryToughnessLife, MandatoryPlayerCastCounter, QualifiedAttackStun,
        EachCombatDouble, EntryGoldCounter, EntryRevealFirstLand, DamageReceivedDraw, EntryBasicLandSearch, DragonEntryReturn,
        InterveningAttackForm, ExpendOpponentDamage, SubtypeCombatHitDraw, FilteredCastOpponentDamage,
    ];

    // The partitions of ObjectEnters that no line of the pool reads yet (an effect after its comma that is a node): they have a
    // partition, and no games until a line needs them, so no line of them is claimed (#6546).

    // The recurring player-hit proof and the expend proof (CR 700.14) cover fixed +1/+1 counters on the bearer (CR 510.2,
    // 603.2c, 122.1a).
    // A new combination read by either of these nodes needs its own games before it can be claimed.
    private static bool IsProved(TriggeredAbilityDef frame)
    {
        if (frame.Effect is EffectDef.SearchForLands) return IsEntryBasicLandSearch(frame);
        if (frame.When is TriggerDef.ObjectEnters { SaysWhen: true } || frame.Effect is EffectDef.ReturnSelfToOwnersHand)
            return IsDragonEntryReturn(frame);
        if (frame.When is TriggerDef.EachCombat || frame.Effect is EffectDef.DoublePowerAndToughness)
            return IsEachCombatDouble(frame);
        if (frame.When is TriggerDef.AttacksSelf { While: not null }) return IsQualifiedAttackStun(frame);
        if (frame.When is TriggerDef.DamageReceivedSelf) return IsDamageReceivedDraw(frame);
        if (frame.When is TriggerDef.ObjectAttacks) return IsAttackingSubtypeToken(frame);
        if (frame.Effect is EffectDef.BecomeCreatureForm) return IsInterveningAttackForm(frame);
        if (frame.Effect is EffectDef.ExileTopForPlay)
            return frame is
            {
                When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
                Effect: EffectDef.ExileTopForPlay { Count: 1, Expiry: ExilePlayExpiry.EndOfTurn },
                If: null, Optional: false, Word: null, Targets.Count: 0,
            };

        if (frame.Effect is EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness })
            return IsEntryToughnessLife(frame);
        if (frame.Effect is EffectDef.RevealFirstLandTapped)
            return IsEntryRevealFirstLand(frame);

        if (frame.When is TriggerDef.SpellCast { IsNoncreatureOrDragon: true })
            return IsFilteredCastOpponentDamage(frame);
        if (FixedOpponentDamage.HasShape(frame.Effect))
            return IsExpendOpponentDamage(frame);

        if (frame.Effect is EffectDef.PutCounters gold && gold.Counter == CounterType.Gold)
            return IsEntryGoldCounter(frame);

        if (frame.Optional) return frame.OptionalCastCounters is not null || IsOptionalEntryDraw(frame);
        if (frame.If is not null) return IsUpkeepDrawWithPowerThreshold(frame)
            || IsSelfEntryDrawWithPowerThreshold(frame) || IsUpkeepTokenWithLandThreshold(frame);

        if (frame.When is TriggerDef.YourCreatureSubtypeHitsAPlayer) return IsSubtypeCombatHitDraw(frame);

        if (frame.When is TriggerDef.SpellCast cast)
            return IsSpellCastPower(frame)
                || IsCreatureCastPump(frame)
                || IsMandatoryPlayerCastCounter(frame)
                || cast.Who == TriggerPlayer.You
                    && frame is { Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } }, Targets.Count: 0, Word: null };

        if (frame.When is TriggerDef.BecomesTarget)
            return frame is
            {
                Effect: EffectDef.DealDamage
                {
                    Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: 3 },
                    PrintedSource: not null, Players: DamagedPlayers.None,
                },
                Targets.Count: 0, Word: null,
            };

        if (frame.Effect is EffectDef.CreateCreatureTokens tokens)
            return IsFixedSelfCreatureToken(frame)
                || CreatureTokenEffectFamily.IsFixedSingle(tokens) && IsCreatureTokenEntry(frame);

        // A trigger that creates predefined tokens has no games yet (#6569):
        // the games compare the power, toughness, keywords and counters of the board, and see no token made.
        return frame.Effect is not EffectDef.CreatePredefinedTokens &&
            (frame.When is TriggerDef.CombatDamageSelf || IsSelfCounters(frame)
                ? frame is
                {
                    When: TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer, PrintedReference: not null } or TriggerDef.Expend,
                    Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } } put,
                    Targets.Count: 0,
                } && put.Counter == CounterType.PlusOnePlusOne && PutCountersEffectFamily.Number(put.Count, put.Counter.Name) is not null
                : Proved.Contains(PartitionOf(frame.When)));
    }

    private static readonly EffectDef.SearchForLands TwoBasicLandsTapped =
        new(LandQuality.Of(basic: true, []), FoundLandsGo.OntoTheBattlefieldTapped) { Count = 2, UpTo = true };

    private static bool IsEntryBasicLandSearch(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this enchantment" },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    } && frame.Effect == TwoBasicLandsTapped;

    internal static bool IsDragonEntryReturn(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon },
            SaysWhen: true, Another: false, OrSelf: false, OneOrMore: false, PrintedReference: null, Under: false,
        },
        Effect: EffectDef.ReturnSelfToOwnersHand { PrintedReference: "this enchantment" },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };

    internal static bool IsDamageReceivedDraw(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.DamageReceivedSelf { PrintedReference: "this creature" },
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
        Optional: false, If: null, Word: null or "Enrage", Targets.Count: 0,
    };

    private static bool IsAttackingSubtypeToken(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectAttacks attack,
        Effect: EffectDef.CreateCreatureTokens tokens,
        Targets.Count: 0, Word: null, Optional: false, If: null,
    } && ObjectAttacksTriggerFamily.IsCreatureSubtype(attack.What) && CreatureTokenEffectFamily.IsFixedSingle(tokens);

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

    private static bool IsEntryRevealFirstLand(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this creature" },
        Effect: EffectDef.RevealFirstLandTapped,
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };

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

    // CR 603.4: the firing's controller must control at least three Dragons at declaration and at resolution.
    internal static bool IsInterveningAttackForm(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { While: null, PrintedReference: var self },
        If: ConditionDef.YouControlAtLeast { Count: 3, Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon } },
        Effect: EffectDef.BecomeCreatureForm { Subtype: CardSubtype.Dragon, Power: 5, Toughness: 5, Keyword: "Flying" } form,
        Targets.Count: 0, Word: null, Optional: false,
    } && self == form.PrintedReference;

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
    private static bool IsFixedSelfCreatureToken(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: { } } or TriggerDef.DiesSelf { PrintedReference: { } },
        Effect: EffectDef.CreateCreatureTokens tokens, Targets.Count: 0, If: null, Optional: false, Word: null,
    } && SelfOfFrame(frame) is { } reference
        && (reference == "this creature" || !reference.StartsWith("this ", StringComparison.OrdinalIgnoreCase))
        && CreatureTokenEffectFamily.CanWrite(tokens);

    private static bool IsSelfCounters(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject };

    private const char Comma = ',';
    private const char CitedComma = '^';

    public TriggeredLineFamily() : base(FamilyName, "CR 603.1", "CR 603.2", "CR 603.3", "CR 603.3a", "CR 603.3d", "CR 603.4", "CR 603.5", "CR 608.2b")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6296",
            Partitions = Proved,
            Wordings = ["each opponent"],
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

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = printed.RecordText;
        if (!MayRead(bare) || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || card.Layout is not (null or "normal")) return null;
        if (FrameOf(bare, card) is not { } frame || !IsProved(frame) || Render(frame) != bare
            || Canonical(bare, card) is not var (line, self)) return null;
        if ((frame.When is TriggerDef.AttacksSelf { While: not null }
            || frame.Effect is EffectDef.BecomeCreatureForm || IsFixedSelfCreatureToken(frame))
            && !LineText.IsA(card, "Creature")) return null;
        // Older families keep their lines: this one is asked only about what none of them reads.
        foreach (var family in DefinitionGenerator.Readers)
            if (family.GetType() != typeof(TriggeredLineFamily) && family.Read(card, printed) is not null) return null;
        // The citation must stand for the same line on its own: a word only this card's row gives a meaning is not read.
        var reading = new LineReading(Name, $"{PartitionOf(frame)};{line.Replace(Comma, CitedComma)}", self);
        return Reread(reading) is not null ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) => Reread(reading)?.Printed;

    /// <summary>The frame a reading stands for, or null when it is not one this family reads.</summary>
    internal static TriggeredAbilityDef? Frame(LineReading reading) => Reread(reading)?.Frame;

    // The words that name the source are the card's, not the citation's: it is read back off the card's own lines.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
        var matches = PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .OfType<LineReading>().Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame && Write(frame, reading.Self ?? "") is not null ? Seq.Of<AbilityDef>(frame) : null;

    private static (string Printed, TriggeredAbilityDef Frame)? Reread(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Rest is not null) return null;
        var at = reading.Parameters.IndexOf(';');
        if (at <= 0) return null;
        var line = reading.Parameters[(at + 1)..].Replace(CitedComma, Comma);
        var self = reading.Self;
        if (self is null == line.Contains(SelfReference.Mark, StringComparison.Ordinal) || self == SelfReference.Mark) return null;

        var printed = self is null ? line : line.Replace(SelfReference.Mark, self, StringComparison.Ordinal);
        var host = Host(self);
        return FrameOf(printed, host) is { } frame && IsProved(frame) && Render(frame) == printed
            && PartitionOf(frame) == reading.Parameters[..at] && Canonical(printed, host) == (line, self)
                ? (printed, frame) : null;
    }

    /// <summary>A card that has no more than the words a line calls it: "this land" is a land's, and any other words are
    /// its name (CR 201.5). What a reading is read back on, whatever card it was read from.</summary>
    internal static CardEntity Host(string? self)
    {
        const string This = "this ";
        if (self is null) return new() { Name = "Source", TypeLine = "Creature" };
        if (!self.StartsWith(This, StringComparison.OrdinalIgnoreCase) || self.Length == This.Length)
            return new() { Name = self, TypeLine = "Creature" };
        var noun = self[This.Length..];
        return new() { Name = "Source", TypeLine = char.ToUpperInvariant(noun[0]) + noun[1..] };
    }

    // The line with the source's words as the mark, and those words; null when the line has two ways of naming it.
    private static (string Line, string? Self)? Canonical(string printed, CardEntity card)
    {
        var line = SelfReference.Normalise(printed, card);
        var at = line.IndexOf(SelfReference.Mark, StringComparison.Ordinal);
        if (at < 0) return line == printed ? (line, null) : null;

        var next = line.IndexOf(SelfReference.Mark, at + 1, StringComparison.Ordinal);
        var tail = line[(at + 1)..(next < 0 ? line.Length : next)];
        var end = tail.Length == 0 ? -1 : printed.IndexOf(tail, at, StringComparison.Ordinal);
        if (end <= at) return null;
        var self = printed[at..end];
        return line.Replace(SelfReference.Mark, self, StringComparison.Ordinal) == printed ? (line, self) : null;
    }

    private static TriggeredAbilityDef? FrameOf(string line, CardEntity card) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, card, out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    private static string PartitionOf(TriggeredAbilityDef frame)
    {
        if (IsInterveningAttackForm(frame)) return InterveningAttackForm;
        if (IsUpkeepTokenWithLandThreshold(frame)) return UpkeepLandTokens;
        if (frame.Effect is EffectDef.ExileTopForPlay) return UpkeepExilePlay;
        if (IsSpellCastPower(frame)) return SpellCastPower;
        if (IsCreatureCastPump(frame)) return CreatureCastPump;
        if (IsEntryToughnessLife(frame)) return EntryToughnessLife;
        if (IsEntryGoldCounter(frame)) return EntryGoldCounter;
        if (IsEntryBasicLandSearch(frame)) return EntryBasicLandSearch;
        if (IsDragonEntryReturn(frame)) return DragonEntryReturn;
        if (IsEntryRevealFirstLand(frame)) return EntryRevealFirstLand;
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

    private static string PartitionOf(TriggerDef when) => when switch
    {
        TriggerDef.EntersSelf => Enters,
        TriggerDef.DiesSelf => Dies,
        TriggerDef.AttacksSelf { While: not null } => QualifiedAttackStun,
        TriggerDef.AttacksSelf => Attacks,
        TriggerDef.ObjectAttacks => AttackingSubtypeTokens,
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
        TriggerDef.YourCreaturesHitAPlayer => CreaturesHit,
        TriggerDef.YourCreatureSubtypeHitsAPlayer => SubtypeCombatHitDraw,
        TriggerDef.YourStep => Step,
        TriggerDef.EachCombat => EachCombatDouble,
        TriggerDef.Expend => Expend,
        TriggerDef.SpellCast => SpellCastDraw,
        TriggerDef.BecomesTarget => BecomesTargetDamage,
        _ => throw new InvalidOperationException($"{FamilyName} has no partition for {when}."),
    };
}
