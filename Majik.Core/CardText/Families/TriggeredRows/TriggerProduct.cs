using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>What the event of a trigger hands the instruction, beside the controller ("you", CR 603.3a), which every
/// event hands. It is asked of the printed shape, not of the row: one row may hold shapes that hand over different
/// things.</summary>
[Flags]
internal enum TriggerOffer : long
{
    None = 0,

    /// <summary>The object the ability is on (CR 201.5), known as it last was if it has left (CR 113.7a).</summary>
    Source = 1,

    /// <summary>The source is still a permanent after the event, so it can be changed. Its own death or departure does not
    /// hand this: the card is a new object (CR 400.7).</summary>
    SourcePermanent = 2,

    /// <summary>"It" is the source. Never declared by a row: it is the trigger's own <see cref="TriggerDef.Referent"/>, which
    /// the grammar reads "it" by.</summary>
    It = 4,

    /// <summary>The one object the event happened to. "One or more" has no such object (CR 603.2c).</summary>
    Object = 8,

    /// <summary>One permanent from a watched entry or declared attack (CR 603.6a, 508.3a).</summary>
    WatchedEntryOrAttack = 1 << 27,

    /// <summary>The exact creature whose combat damage reached you (CR 400.7, 510.2).</summary>
    CombatDealer = 8388608,

    /// <summary>The exact creature named by the event, still on the battlefield when the event happens (CR 400.7).</summary>
    BattlefieldCreature = 1 << 28,

    /// <summary>The player the event names ("that player").</summary>
    Player = 16,

    /// <summary>One scalar supplied by this event. An instruction asks for its meaning as well as this slot.</summary>
    Amount = 32,

    /// <summary>The player the attack is against ("defending player", CR 508.5).</summary>
    DefendingPlayer = 64,

    /// <summary>The X announced for the spell that became the source (CR 107.3m).</summary>
    AnnouncedX = 128,

    /// <summary>A token the instruction makes is no new event of the kind (CR 603.2). An entry event does not hand this: a
    /// copy could trigger the ability again without end. That is a legal loop and a draw (CR 104.4b), but the engine ends one
    /// only at the cap of <see cref="Game.LoopSafetyNet"/>, which a growing board does not reach in usable time. The need goes
    /// when the engine ends such a loop (project 355280568).</summary>
    Once = 256,

    /// <summary>A new creature token that is no copy is no new event of the kind (CR 111.2, 603.2). An entry that a token
    /// could be does not hand this, for the reason <see cref="Once"/> gives.</summary>
    NewToken = 512,

    /// <summary>A new Incubator token cannot repeat this event (CR 111.10i, 104.4b).</summary>
    NoIncubator = 1L << 50,

    /// <summary>A new creature token, which is no land, is no new event of the kind (CR 111.2, 603.2). An event that hands
    /// <see cref="NewToken"/> hands this; a watched land hands it too. Only the "instead" row asks it, so far.</summary>
    NoLandToken = 1024,

    /// <summary>A copy of "this creature" is no new event of the kind: it is no land (CR 707.2). An event that hands
    /// <see cref="Once"/> hands this; a watched land hands it too. Only the "instead" row asks it, so far.</summary>
    NoLandCopy = 2048,

    /// <summary>The source is an Aura, so it has a host as it enters, and keeps the last one it had if it has left
    /// (CR 303.4f, 608.2h).</summary>
    Host = 4096,

    /// <summary>The attack of the creature the instruction refers to (CR 508.1b, 508.7a).</summary>
    Attack = 8192,

    /// <summary>The source's own creature entry, with its proved targeted instructions.</summary>
    SelfCreatureEntry = 1 << 30,

    /// <summary>The intervening condition established that the trigger's controller cast the source (CR 603.4).</summary>
    CastSource = 4194304,

    /// <summary>The damage actually dealt in one combat hit to a player (CR 120.4b, 510.2).</summary>
    CombatDamageAmount = Amount | 16384,

    /// <summary>The number of occurrences chosen as the spell was cast (CR 115.9a, 601.2c).</summary>
    CastTargetCountAmount = Amount | 32768,

    /// <summary>The mana value of the spell as cast (CR 202.3e, 601.2i).</summary>
    SpellManaValueAmount = Amount | 65536,

    /// <summary>The cards actually discarded together by the player named by the event (CR 603.2c, 701.9a).</summary>
    DiscardAmount = Amount | (1L << 32),

    /// <summary>The life actually gained from this source, after replacements (CR 119.9, 614.6).</summary>
    LifeGainAmount = Amount | (1L << 33),

    /// <summary>The qualifying attackers in the declaration, counted as they were declared (CR 508.1, 508.4).</summary>
    AttackersAmount = Amount | (1L << 45),

    /// <summary>The count of kicker costs paid for the announced spell (CR 702.33d).</summary>
    CastKickerAmount = Amount | (1L << 57),

    /// <summary>The source is the same card in the graveyard (CR 400.7, 603.4).</summary>
    SourceGraveyard = 1L << 34,

    /// <summary>The exact spell whose choice of targets fired this ability (CR 115.7, 707.10c).</summary>
    TargetingSpell = 1L << 35,

    /// <summary>The individual creature that entered or left, able to deal damage even after departure (CR 608.2h).</summary>
    DamageDealer = 1L << 36,

    /// <summary>Actual damage to or from the bearer of a trigger in one event (CR 120.4, 603.2c).</summary>
    DamageReceivedAmount = Amount | (1L << 37),
    CombatDamageReceivedAmount = Amount | (1L << 38),
    DamageDealtAmount = Amount | (1L << 39),
    CombatDamageDealtAmount = Amount | (1L << 40),

    /// <summary>The individual subject has a current or last known controller (CR 608.2h).</summary>
    ObjectController = 1L << 41,

    /// <summary>The games of this event play what a watcher does about the one creature it names: fixed damage to it or by it,
    /// a counter on the watcher, exile of the watcher's own host (CR 400.7, 603.2, 608.2h). A new event whose games do so
    /// hands this, and no instruction row changes.</summary>
    WatchedSubject = 1L << 42,

    /// <summary>The player who controlled the source or spell when it dealt damage (CR 120.7, 609.7a).</summary>
    DamageSourceController = 1L << 43,
    DamageSpellController = 1L << 44,

    /// <summary>The player named by the trigger is an opponent of its controller (CR 102.2, 109.5).</summary>
    NamedOpponent = 1L << 54,

    /// <summary>The actual spell cast in this event (CR 601.2i, 608.2h). No row declares it: the product adds it from
    /// <see cref="TriggerDef.NamesExactCast"/>.</summary>
    ExactCast = 131072,

    /// <summary>The original cohort of attackers from one declaration (CR 508.1, 508.4).</summary>
    AttackDeclaration = 262144,

    /// <summary>The mana actually paid for a spell cast (CR 106.1, 601.2h–i), independent of <see cref="Amount"/>.</summary>
    CastManaSpent = 524288,

    /// <summary>The firing names a directly attacked player, so resolution can find their current attackers' controllers (CR 508.6).</summary>
    OpponentsAttackingThatPlayer = 1048576,

    /// <summary>The controller declared an attack (CR 508.3, 508.6).</summary>
    ControllerAttacks = 16777216,

    /// <summary>The active player named by the step that fired this ability (CR 102.1, 603.2).</summary>
    TurnPlayer = 1 << 25,

    /// <summary>The card types of the chosen spell face when it was cast (CR 205.2a, 601.2i).</summary>
    CastSpellTypes = 2097152,

    /// <summary>The card object created by a discard (CR 400.7, 701.9a).</summary>
    DiscardedCard = 1 << 29,

    /// <summary>The original object chosen during the temptation, if any (CR 701.54a,d).</summary>
    RingChoice = 1L << 51,

    /// <summary>The spell or ability whose choice of targets fired this ability, and its controller (CR 603.2, 608.2h).</summary>
    TargetingObject = 1L << 52,
}

internal enum TriggerAmountKind : byte
{
    None,
    CombatDamage,
    CastTargetCount,
    Discard,
    LifeGain,
    DamageReceived,
    CombatDamageReceived,
    DamageDealt,
    CombatDamageDealt,
    Attackers,
}

/// <summary>
/// The event side of one row of the triggered product: the exact <see cref="TriggerDef"/> shape, what it offers, and the zone
/// the ability works from. A new event is one file here with its game (<c>TriggerEventGame</c>), and no instruction changes.
/// </summary>
internal abstract class TriggerEventRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>What this shape of the row's events hands over. Declare only what an instruction's games read on it.</summary>
    internal abstract TriggerOffer Offers(TriggerDef trigger);

    /// <summary>Which event inputs the instruction must actually use when the event has a narrower proof.</summary>
    internal virtual TriggerOffer RequiredInstructionOffers(EffectDef effect) => TriggerOffer.None;

    internal virtual ZoneType FunctionsIn => ZoneType.Battlefield;
    internal virtual ZoneType ZoneFor(EffectDef effect) => FunctionsIn;
    internal virtual EffectDef? ReadSourceInstruction(string words) => null;

    internal virtual bool RoutesThroughWatchedProduct => false;

    internal virtual string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer) => null;

    /// <summary>Whether this event's row has proved the instruction.</summary>
    internal virtual bool AcceptsInstruction(EffectDef effect) => true;
    internal virtual bool AcceptsPair(TriggerDef trigger, EffectDef effect) => true;
    internal virtual bool AcceptsInstruction(TriggerDef trigger, EffectDef effect) => AcceptsInstruction(effect);
    internal virtual bool AcceptsCondition(ConditionDef? condition) => true;
    internal virtual bool AcceptsCondition(TriggerDef trigger, ConditionDef? condition) => AcceptsCondition(condition);

    /// <summary>No other reader of the family has this event: every frame whose effect is an instruction row's record is the
    /// product's, proved or not.</summary>
    internal virtual bool ReservesRecords => false;

    /// <summary>The instruction makes this event again for the same ability, so the pair would repeat until it runs out of
    /// what it uses (CR 104.4b). No game plays it, and no line of it is claimed.</summary>
    internal virtual bool Repeats(TriggerDef trigger, EffectDef effect) => false;

    internal virtual bool Repeats(TriggerDef trigger, EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        Repeats(trigger, effect);

    /// <summary>The event is a permanent leaving the battlefield, so it is matched as the game stood before the move
    /// (CR 603.10a). Only conditions whose own row supports this timing are admitted.</summary>
    internal virtual bool LooksBack => false;

    internal abstract bool Matches(TriggerDef trigger);
}

/// <summary>
/// The instruction side of one row: the exact <see cref="EffectDef"/> shape, what it needs from the event, and the words no
/// whole-effect reader of the grammar gives it. A new instruction is one file here with its game
/// (<c>TriggerInstructionGame</c>), and no event changes.
/// </summary>
internal abstract class TriggerInstructionRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>Whether to pair this row with trigger events. The shared instruction registry also holds rows for other hosts.</summary>
    internal virtual bool HasTriggerRoute => true;
    internal virtual InstructionExposure? Exposure => null;
    internal virtual bool MatchesExposed(EffectDef effect) => Matches(effect);
    internal virtual bool AcceptsHost(InstructionHost host, IReadOnlyList<TargetSpec> targets) => true;
    internal virtual bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        AcceptsHost(host, targets);
    internal virtual int? TargetSlot(EffectDef effect) => null;
    internal virtual EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) => Read(phrase, session);

    /// <summary>What this effect reads from the event, by its own words (<see cref="Named"/>).</summary>
    internal virtual TriggerOffer Needs(EffectDef effect) => TriggerOffer.None;
    internal virtual TriggerOffer Needs(EffectDef effect, InstructionHost host) => Needs(effect);

    /// <summary>An instruction proved with the controller alone, including on events with narrower operand proofs.</summary>
    internal virtual bool UsesOnlyController => false;

    internal virtual bool UsesControllerAlone(EffectDef effect) => UsesOnlyController;

    /// <summary>Whether the effect is this row's record, whatever its values.</summary>
    internal abstract bool Records(EffectDef effect);

    internal virtual bool ReservesLegacyRecords => true;

    /// <summary>Whether the effect is one the row's games play. A target's slot is not asked: <see cref="Takes"/> says how
    /// many targets there are.</summary>
    internal abstract bool Matches(EffectDef effect);

    /// <summary>Whether these are the targets of <paramref name="effect"/> the row's games choose (CR 603.3d). A row without
    /// targets takes none; one target is <see cref="One"/>.</summary>
    internal virtual bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => targets.Count == 0;

    /// <summary>Whether the effect may be one step of a joined instruction (<see cref="JoinedRow"/>): it reads nothing an
    /// earlier step did, and a game joins it.</summary>
    internal virtual bool Joins(EffectDef effect) => OrderedSteps.Independent(effect);

    /// <summary>Hosts with games for this row as an independent step. This does not expose a new standalone line.</summary>
    internal virtual InstructionHost JoinedHosts => 0;
    /// <summary>The first words of each step this row reads in a joined activation, in lower case, or its verb between
    /// spaces when the step starts with the source (" deals "). A line with none is turned down unread.</summary>
    internal virtual IReadOnlyList<string> JoinedWords => [];
    internal virtual bool MatchesJoined(EffectDef effect) => Matches(effect) && Joins(effect);
    internal virtual bool MatchesJoined(EffectDef effect, InstructionHost host) => MatchesJoined(effect);
    internal virtual bool TakesJoined(EffectDef effect, IReadOnlyList<TargetSpec> targets) => Takes(effect, targets);
    internal virtual EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => null;

    /// <summary>Whether the instruction has a proof for the event and condition (CR 603.2, 603.4).</summary>
    internal virtual bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) => true;

    /// <summary>Whether "you may" before the effect is proved too (CR 603.5).</summary>
    internal virtual bool MayBeOptional(EffectDef effect) => false;

    /// <summary>As <see cref="MayBeOptional(EffectDef)"/>, for a row that plays the choice only on some frames.</summary>
    internal virtual bool MayBeOptionalIn(TriggeredAbilityDef frame) => MayBeOptional(frame.Effect);

    /// <summary>Whether <see cref="Read"/> takes its own "you may", the choice being part of the record.</summary>
    internal virtual bool SaysItsOwnMay => false;

    /// <summary>The words that follow "you may", for an instruction that changes its verb there ("have it deal").</summary>
    internal virtual string OptionalWords(string words) => words;

    internal virtual EffectDef? Read(Phrase phrase, Grammar.Session session) => null;

    /// <summary>The words <see cref="Read"/> takes, or null when the grammar's own families print the effect.</summary>
    internal virtual string? Render(EffectDef effect, IRenderer renderer) => null;

    /// <summary>One target, or "up to one", in <paramref name="zone"/>. A phrase that names the event ("that player
    /// controls") or another request has another filter or rule, and is not taken.</summary>
    protected static bool One(IReadOnlyList<TargetSpec> targets, ZoneType zone) => targets is
        [{ Min: 0 or 1, Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null }, Filter: ZoneSelector chosen }]
        && chosen.Zone == zone;

    /// <summary>One slot of one or more permanents, any count the phrase reader prints ("one or two", "up to seven"), but no
    /// unbounded "any number of": chosen
    /// together (CR 601.2c) and each asked again as the ability resolves (CR 608.2b).</summary>
    protected static bool Several(IReadOnlyList<TargetSpec> targets, ZoneType zone) => targets is
        [{ Max: >= 1 and <= 10, Rules: { DistinctFromRequest: null, ControlledByRequest: null }, Filter: ZoneSelector chosen }]
        && chosen.Zone == zone;

    /// <summary>What an effect on the source needs, by the words that name it: "it" is the source only where the event says
    /// so. After another permanent's event "it" is that permanent, or a card in the graveyard (CR 400.7).</summary>
    protected static TriggerOffer Named(string? words, TriggerOffer needed) =>
        string.Equals(words, "it", StringComparison.OrdinalIgnoreCase) ? needed | TriggerOffer.It : needed;

    protected static TriggerOffer Changes(Affected? who) =>
        Named((who as Affected.ThisObject)?.PrintedReference, TriggerOffer.SourcePermanent);
}

/// <summary>
/// The condition side of one row: an intervening "if" (CR 603.4) the product's games make true, false at the event and
/// false as the ability resolves. The argument for combining it with any pair is that it is one check before the
/// instruction, which reads nothing of it. The one list of the conditions a trigger may ask: a new condition is one file
/// here with its game (<c>TriggerConditionGame</c>), and no event or instruction changes.
/// </summary>
internal abstract class TriggerConditionRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    internal abstract bool Matches(ConditionDef condition);

    /// <summary>The condition's games also ask what was true before a departure (CR 603.10a).</summary>
    internal virtual bool LooksBack => false;

    /// <summary>Whether the condition can ask this particular event.</summary>
    internal virtual bool AcceptsEvent(TriggerDef trigger) => true;

    /// <summary>Whether this instruction has a proof beside the condition.</summary>
    internal virtual bool AcceptsInstruction(EffectDef effect) => true;

    /// <summary>What this condition makes safe for the instruction, beyond what the event offers by itself.</summary>
    internal virtual TriggerOffer Offers => TriggerOffer.None;

    /// <summary>What the condition reads from the event.</summary>
    internal virtual TriggerOffer Needs(ConditionDef condition) => TriggerOffer.None;
    internal virtual TriggerOffer Needs(TriggerDef trigger, ConditionDef condition) => Needs(condition);
}

/// <summary>
/// A row of the product whose instruction is played on events of its own, by its own games, and on no event row: the
/// shapes that were partitions before the product. Its records keep its id. A slice that adds the event row for one of its
/// events drops that event here.
/// </summary>
internal abstract class TriggerOwnEventRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>The line is read on a creature only.</summary>
    internal virtual bool RequiresCreature => false;

    /// <summary>The shape is this row's, proved or not: it cannot fall through to a broader proof.</summary>
    internal abstract bool Reserves(TriggeredAbilityDef frame);

    /// <summary>The frame is one the row's games play.</summary>
    internal abstract bool Accepts(TriggeredAbilityDef frame);

    /// <summary>The row's frame for the words after the trigger, its comma and any "if" the frame reads as a condition, or
    /// null. A row whose shape the frame's other readers already take reads nothing.</summary>
    internal virtual TriggeredAbilityDef? Read(TriggeredWordsAfter words) => null;

    /// <summary>The words <see cref="Read"/> takes for <paramref name="frame"/>, or null.</summary>
    internal virtual string? Render(TriggeredAbilityDef frame) => null;

    /// <summary>Whether <paramref name="effect"/>, though it starts with "if ", is read whole by the row: a qualification of
    /// the event and no condition of the board (CR 603.4).</summary>
    internal virtual bool ReadsItsOwnIf(string effect) => false;
}

/// <summary>What a row of its own events reads its frame from.</summary>
internal readonly record struct TriggeredWordsAfter(TriggerDef Trigger, string Effect, string? Word, ConditionDef? Condition,
    Phrase Phrase);

/// <summary>
/// The one product of events and instructions (#352971238): a pair is allowed when the event offers all the instruction
/// needs. A frame whose event is no event row, or whose effect is no instruction row, is in no row and is not claimed.
/// </summary>
internal static class TriggerProduct
{
    internal static ImmutableArray<TriggerEventRow> Events { get; } = TriggeredLinePartition.Discover<TriggerEventRow>();

    private static readonly Lazy<WatchedEventRoutes> Routes = new(() => WatchedEventRoutes.Build(Events, Grammar.Engine));

    internal static bool AllowsNonpermanentHost(ReadOnlySpan<char> body) => Routes.Value.AllowsNonpermanentHost(body);

    internal static ImmutableArray<TriggerInstructionRow> Instructions { get; } =
        [.. InstructionRows.All.Where(row => row.HasTriggerRoute)];

    internal static ImmutableArray<TriggerOwnEventRow> OwnEventRows { get; } =
        TriggeredLinePartition.Discover<TriggerOwnEventRow>();

    internal static ImmutableArray<TriggerConditionRow> Conditions { get; } =
        TriggeredLinePartition.Discover<TriggerConditionRow>();

    internal static TriggerConditionRow? ConditionOf(ConditionDef condition)
    {
        TriggerConditionRow? found = null;
        foreach (var row in Conditions)
        {
            if (!row.Matches(condition)) continue;
            if (found is not null)
                throw new InvalidOperationException($"Condition rows '{found.Id}' and '{row.Id}' match one condition.");
            found = row;
        }
        return found;
    }

    /// <summary>Whether the event can be asked the condition: a row plays it, and the event hands over what it reads.</summary>
    internal static bool Asks(TriggerEventRow on, TriggerDef trigger, ConditionDef condition) =>
        ConditionOf(condition) is { } row && (!on.LooksBack || row.LooksBack) && row.AcceptsEvent(trigger)
        && (row.Needs(trigger, condition) & ~OffersOf(on, trigger)) == 0
        && (!on.LooksBack || condition is not ConditionDef.Joined joined
            || Asks(on, trigger, joined.Left) && Asks(on, trigger, joined.Right));

    internal static TriggerOwnEventRow? OwnEventRowOf(TriggeredAbilityDef frame)
    {
        TriggerOwnEventRow? found = null;
        foreach (var row in OwnEventRows)
        {
            if (!row.Reserves(frame)) continue;
            if (found is not null) throw new InvalidOperationException($"Rows '{found.Id}' and '{row.Id}' reserve one frame.");
            found = row;
        }
        return found;
    }

    internal static Phrase EffectWords(string words, CardEntity? card, TriggerDef trigger, ConditionDef? condition = null)
    {
        var offers = OffersOf(trigger);
        // "You create" keeps the watched-damage context even for a fixed number of tokens.
        var namesTokenCreator = trigger.NamesTokenCreator
            && words.StartsWith(CreatureTokenEffectFamily.YouCreate, StringComparison.Ordinal);
        return new(words, card, EffectReferent(trigger, condition, words))
        {
            EventAmount = words.Contains("that many", StringComparison.Ordinal)
                || words.Contains("that much", StringComparison.Ordinal)
                || words.Contains("that amount of damage", StringComparison.Ordinal)
                || namesTokenCreator
                ? AmountKind(offers) : TriggerAmountKind.None,
            HasNamedPlayer = (offers & TriggerOffer.Player) != 0,
            HasExactCast = (offers & TriggerOffer.ExactCast) != 0,
            HasTargetingSpell = (offers & TriggerOffer.TargetingSpell) != 0,
            HasTargetingEntry = (offers & TriggerOffer.TargetingObject) != 0,
            HasAnnouncedCastCharacteristics = trigger is TriggerDef.SpellCast
                { TargetsAtCast: not TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount },
        };
    }

    private static Referent EffectReferent(TriggerDef trigger, ConditionDef? condition, string? words = null)
    {
        // CR 201.5, 603.4. A condition that explicitly names the original permanent can supply "it".
        // An event whose source is already gone supplies only its own departed-source reference.
        if (condition is ConditionDef.SourceTapState { ChecksEnchantedCreature: true }
            && EventOf(trigger) is { } attached && Asks(attached, trigger, condition))
            return Referent.EnchantedCreature;
        if (condition is (ConditionDef.SourceEnteredThisTurn { Subject: not "it" }
                or ConditionDef.SelfHasFewerCounters { PrintedReference: not "it" }
                or ConditionDef.SourceCardType or ConditionDef.SourceSuspected)
            && trigger.Referent != Referent.DepartedSource && EventOf(trigger) is { } on
            && Asks(on, trigger, condition))
            return Referent.Source;
        return words is null ? trigger.Referent : trigger.ReferentInInstruction(words);
    }

    internal static TriggerOffer OffersOf(TriggerDef trigger) => trigger is TriggerDef.SpellCastFromHand
        ? TriggerOffer.SpellManaValueAmount : EventOf(trigger) is { } on ? OffersOf(on, trigger) : TriggerOffer.None;

    // The trigger record alone says whether its event is a cast that a copy can name (CR 601.2i, 707.10).
    internal static TriggerOffer OffersOf(TriggerEventRow on, TriggerDef trigger)
    {
        var offers = on.Offers(trigger) | (trigger.NamesExactCast ? TriggerOffer.ExactCast : TriggerOffer.None);
        return (offers & TriggerOffer.NewToken) != 0 ? offers | TriggerOffer.NoIncubator : offers;
    }

    private static TriggerAmountKind AmountKind(TriggerOffer offers) => offers switch
    {
        _ when offers.HasFlag(TriggerOffer.DamageReceivedAmount) => TriggerAmountKind.DamageReceived,
        _ when offers.HasFlag(TriggerOffer.CombatDamageReceivedAmount) => TriggerAmountKind.CombatDamageReceived,
        _ when offers.HasFlag(TriggerOffer.DamageDealtAmount) => TriggerAmountKind.DamageDealt,
        _ when offers.HasFlag(TriggerOffer.CombatDamageDealtAmount) => TriggerAmountKind.CombatDamageDealt,
        _ when (offers & TriggerOffer.CombatDamageAmount) == TriggerOffer.CombatDamageAmount => TriggerAmountKind.CombatDamage,
        _ when (offers & TriggerOffer.CastTargetCountAmount) == TriggerOffer.CastTargetCountAmount => TriggerAmountKind.CastTargetCount,
        _ when (offers & TriggerOffer.DiscardAmount) == TriggerOffer.DiscardAmount => TriggerAmountKind.Discard,
        _ when (offers & TriggerOffer.LifeGainAmount) == TriggerOffer.LifeGainAmount => TriggerAmountKind.LifeGain,
        _ when offers.HasFlag(TriggerOffer.AttackersAmount) => TriggerAmountKind.Attackers,
        _ => TriggerAmountKind.None,
    };

    internal static TriggerOffer AmountNeeds(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        var needs = effect.EventAmountNeeds;
        for (var i = 0; i < targets.Count; i++)
            needs |= targets[i].Filter switch
            {
                CastManaValuePermanentSelector => TriggerOffer.SpellManaValueAmount,
                GraveyardManaValueSelector live => live.Maximum.EventAmountOffer,
                TriggeringPlayerPermanentSelector => TriggerOffer.Player,
                _ => TriggerOffer.None,
            };
        if (effect is EffectDef.Modal modal)
            foreach (var mode in modal.Modes) needs |= AmountNeeds(mode.Effect, mode.Targets);
        return needs;
    }

    // Rendering and source emission can be asked about a hand-constructed frame with incompatible event words.
    internal static bool HasCompatibleAmount(TriggeredAbilityDef frame)
    {
        var needs = AmountNeeds(frame.Effect, frame.Targets);
        if (needs == TriggerOffer.None) return true;
        var offers = OffersOf(frame.When);
        // A row that holds the whole frame proves its own amount.
        return (offers & needs) == needs && AllowsAmountCondition(needs, frame.If) || OwnEventRowOf(frame)?.Accepts(frame) == true;
    }

    internal static bool Allows(TriggerEventRow on, TriggerDef trigger, TriggerInstructionRow then, EffectDef effect,
        IReadOnlyList<TargetSpec>? targets = null, ConditionDef? condition = null)
    {
        targets ??= [];
        var controllerOnly = then.UsesControllerAlone(effect);
        if (!on.AcceptsCondition(trigger, condition) || !on.AcceptsPair(trigger, effect)
            || (!controllerOnly && !on.AcceptsInstruction(trigger, effect)) || !then.Takes(effect, targets)
            || !then.AcceptsEvent(trigger, effect, condition) || on.Repeats(trigger, effect, targets)) return false;
        var offers = OffersOf(on, trigger);
        if (condition is not null && Asks(on, trigger, condition))
        {
            var row = ConditionOf(condition)!;
            // CR 603.4: what only its own games prove stays with the instructions they play, whoever the instruction asks for.
            if (!row.AcceptsInstruction(effect)) return false;
            offers |= row.Offers;
        }
        if (EffectReferent(trigger, condition) is Referent.Source or Referent.DepartedSource) offers |= TriggerOffer.It;
        if ((offers & TriggerOffer.NewToken) != 0) offers |= TriggerOffer.NoLandToken;
        if ((offers & TriggerOffer.Once) != 0) offers |= TriggerOffer.NoLandCopy;
        var needs = then.Needs(effect);
        var required = controllerOnly ? TriggerOffer.None : on.RequiredInstructionOffers(effect);
        var amount = AmountNeeds(effect, targets);
        return (amount & ~offers) == 0 && AllowsAmountCondition(amount, condition)
            && (needs & required) == required
            && ((needs | NeedsOf(targets)) & ~offers) == 0;
    }

    // The event-sized token batch is proved on unconditional hits (CR 603.4).
    private static bool AllowsAmountCondition(TriggerOffer needs, ConditionDef? condition) =>
        (condition is null || (needs & TriggerOffer.NewToken) == 0)
        && (condition is not ConditionDef.TriggeringSpellWasKicked
            || (needs & TriggerOffer.SpellManaValueAmount) != TriggerOffer.SpellManaValueAmount);

    // "another target creature" and "target creature blocking this creature" are measured from the source (CR 113.7a).
    private static TriggerOffer NeedsOf(IReadOnlyList<TargetSpec> targets)
    {
        var needs = TriggerOffer.None;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.Filter is AnnouncedXSelector { Basis: ZoneSelector { Zone: ZoneType.Graveyard } })
                needs |= TriggerOffer.AnnouncedX;
            var selector = target.Filter is AnnouncedXSelector bounded ? bounded.Basis : target.Filter;
            if (selector is DefendingPlayerPermanentSelector or ZoneSelector { Graveyard: GraveyardTargetScope.DefendingPlayer })
                needs |= TriggerOffer.DefendingPlayer;
            if (selector is TriggeringPlayerPermanentSelector or ZoneSelector { Graveyard: GraveyardTargetScope.TriggeringPlayer })
                needs |= TriggerOffer.Player;
            if (target.Rules.NotItsSource || selector is GraveyardManaValueSelector { Maximum: QuantityDef.SourcePower }
                || selector is ZoneSelector { Filter: var filter } && LiveDefinition.ReadsTheSource(filter))
                needs |= TriggerOffer.Source;
            if (target.Rules.NotTheEventObject) needs |= TriggerOffer.Object;
        }
        return needs;
    }

    internal static WatchedTriggerEventRow? WatchedOnly(TriggerDef trigger) => Routes.Value.For(trigger);

    internal static TriggerEventRow? EventOf(TriggerDef trigger)
    {
        TriggerEventRow? found = WatchedOnly(trigger);
        foreach (var row in Routes.Value.Legacy)
        {
            if (!row.Matches(trigger)) continue;
            if (found is not null) throw new InvalidOperationException($"Event rows '{found.Id}' and '{row.Id}' match one trigger.");
            found = row;
        }
        return found;
    }

    internal static TriggerInstructionRow? InstructionOf(EffectDef effect)
    {
        TriggerInstructionRow? found = null;
        foreach (var row in Instructions)
        {
            if (!row.Matches(effect) && !(row is JoinedRow && JoinedRow.IsDrawThenGroupPump(effect))) continue;
            if (found is not null)
                throw new InvalidOperationException($"Instruction rows '{found.Id}' and '{row.Id}' match one effect.");
            found = row;
        }
        return found;
    }

    // Keep the legacy reservation and join surfaces: exposing a row does not give it a place in either.
    internal static TriggerInstructionRow? InstructionFor(TriggeredAbilityDef frame)
    {
        var legacy = InstructionOf(frame.Effect);
        if (ControlledCreatureGroupCountersRow.IsPlacement(frame.Effect))
        {
            if (legacy is not null && (!frame.Optional || legacy.MayBeOptional(frame.Effect))
                && EventOf(frame.When) is { } on && Allows(on, frame.When, legacy, frame.Effect, frame.Targets, frame.If))
                return legacy;

            return InstructionRows.Of(frame.Effect, frame.Targets, InstructionHost.Trigger, InstructionOffers(frame.When));
        }

        if (legacy is not null) return legacy;
        var exposed = InstructionRows.Of(frame.Effect, frame.Targets,
            InstructionHost.Trigger, InstructionOffers(frame.When));
        return frame.Optional && exposed?.MayBeOptional(frame.Effect) != true ? null : exposed;
    }

    internal static EffectDef? ReadExposed(Phrase words, Grammar.Session session, TriggerDef trigger) =>
        InstructionRows.MayRead(words.Text, InstructionHost.Trigger)
            ? InstructionRows.Read(words, session, InstructionHost.Trigger, InstructionOffers(trigger)) : null;

    private static TriggerOffer InstructionOffers(TriggerDef trigger) => OffersOf(trigger)
        | (trigger.Referent is Referent.Source or Referent.DepartedSource ? TriggerOffer.It : TriggerOffer.None);

    internal static bool IsRecord(EffectDef effect)
    {
        foreach (var row in Instructions)
            if (row.ReservesLegacyRecords && row.Records(effect)) return true;
        return false;
    }

    /// <summary>The words of an effect its row reads for itself, or null.</summary>
    internal static string? RenderOwnWords(EffectDef effect, IRenderer renderer, bool optional = false) =>
        InstructionOf(effect) is { } row && row.Render(effect, renderer) is { } words
            ? optional ? row.OptionalWords(words) : words : null;

    /// <summary>The words of an effect after "you may" or with it, as a row that says its own may reads them.</summary>
    internal static EffectDef? ReadOwnMay(Phrase phrase, Grammar.Session session) =>
        ReadOwnWords(phrase, session, OwnMayRows);

    /// <summary>The words a row reads for itself, or null for any other words.</summary>
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session) =>
        ReadOwnWords(phrase, session, AllInstructions);

    // Boxed once: the list is the key the rows' reading is held under.
    private static readonly IReadOnlyList<TriggerInstructionRow> AllInstructions = Instructions;
    private static readonly IReadOnlyList<TriggerInstructionRow> OwnMayRows = [.. Instructions.Where(row => row.SaysItsOwnMay)];

    // Each event row's trigger asks for the same words: the rows are asked once a card.
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session,
        IReadOnlyList<TriggerInstructionRow> rows) =>
        session.Once<EffectDef>(rows, NodeKind.Effect, phrase, (asking, _, words) =>
            {
                for (var i = 0; i < rows.Count; i++)
                    if (rows[i].Read(words, asking) is { } read) return read;
                return null;
            });
}
