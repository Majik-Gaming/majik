using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Targeting;

/// <summary>
/// #4601 (structural step 7.4) — one target requirement of a spell or ability,
/// as data (CR 115.1, 601.2c, 602.2b, 603.3d): what can be chosen
/// (<see cref="Filter"/>), how many (<see cref="Min"/> to <see cref="Max"/>; "up
/// to" and "any number" have a minimum of 0, CR 115.1d, 601.2c), and the rules
/// on the choice (<see cref="Rules"/>).
///
/// <para>Every question about a target is answered from the spec by
/// <see cref="TargetEvaluator"/>, one evaluation: the candidates offered when
/// the spell is cast or the ability is put on the stack (CR 601.2c), the
/// client's highlight (the prompt carries exactly those candidates), whether
/// the action can be taken at all (the dry run, CR 601.2c / 602.2b) and whether
/// a chosen target is still legal as the spell or ability resolves (CR 608.2b).
/// They cannot disagree.</para>
///
/// <para><see cref="Description"/> is the printed phrase. It labels the prompt.
/// Typed selectors carry their own restrictions. A described selector reads its
/// kind and restrictions from the phrase (CR 115.1).</para>
/// </summary>
public sealed record TargetSpec(
    [property: DefinitionDerived("An omitted filter is the selector described by the stored phrase.")] Selector Filter,
    int Min, int Max,
    [property: DefinitionDerived("An omitted rules value is read from the stored phrase.")] TargetRules Rules)
{
    [DefinitionConstructor]
    private static TargetSpec FromDefinition(string description = "", Selector? filter = null, int min = 1, int max = 1,
        TargetRules? rules = null, bool countIsX = false, QuantityDef? maximumQuantity = null)
    {
        if (description.Length == 0 && filter is CombatDamagedPlayerSelector damaged)
            description = damaged.Description;
        if (filter is null && description.Length == 0)
            throw new ArgumentException("A target without a description needs a filter.", nameof(filter));
        var spec = new TargetSpec(filter ?? Selector.Described(description), min, max, rules ?? TargetRules.FromPhrase(description))
        { Description = description, CountIsX = countIsX, MaximumQuantity = maximumQuantity };
        return spec.HasConflictingExactCount
            ? throw new ArgumentException("An exact X target cannot have another count.", nameof(countIsX))
            : spec;
    }

    // Omission reconstructs exactly the phrase's selector and rules. A distinct filter or rules value is retained.
    [DefinitionMember(nameof(Filter))]
    private Selector? TextFilter => Description.Length > 0 && Filter.Equals(Selector.Described(Description)) ? null : Filter;

    [DefinitionMember(nameof(Rules))]
    private TargetRules? TextRules => Rules == TargetRules.FromPhrase(Description) ? null : Rules;

    /// <summary>The upper bound read once when targets are declared (CR 601.2c, 602.2b, 603.3d).
    /// A spell or ability having this bound does not by itself announce an X.</summary>
    public QuantityDef? MaximumQuantity { get; init; }

    /// <summary>Both bounds are the X announced for the spell (CR 601.2b–c).</summary>
    public bool CountIsX { get; private init; }

    /// <summary>The printed target phrase ("target creature an opponent controls").</summary>
    [DefinitionDerived("A combat history target derives its prompt from the selector's printed reference.")]
    public string Description { get; init; } = string.Empty;

    [DefinitionMember(nameof(Description))]
    private string TextDescription =>
        Filter is CombatDamagedPlayerSelector damaged && Description == damaged.Description ? string.Empty : Description;

    /// <summary>One optional battlefield target controlled by each opponent (CR 601.2c).</summary>
    public bool EachOpponent => SeatBinding?.EachOpponent == true;

    internal TargetSeatLayout.Binding? SeatBinding { get; init; }

    // The announcement fixes this seat for rechecks and for new targets of a copy (CR 608.2b, 707.10).
    internal Guid? OpponentSeat => SeatBinding?.Seat;

    /// <summary>Repeats this optional battlefield requirement for each opponent (CR 601.2c).</summary>
    public TargetSpec ForEachOpponent() =>
        this is { Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield }, Min: 0, Max: 1, MaximumQuantity: null }
            ? this with { SeatBinding = TargetSeatLayout.Binding.Declared }
            : throw new InvalidOperationException("An opponent partition takes up to one battlefield target per seat.");

    /// <summary>A spec read from a printed phrase: the engine's reading of the
    /// phrase is the filter (<see cref="Selector.Described"/>), and "another"
    /// in it excludes the source (CR 115.1).</summary>
    public static TargetSpec Target(string phrase, int min = 1, int max = 1) =>
        new(Selector.Described(phrase), min, max, TargetRules.FromPhrase(phrase)) { Description = phrase };

    /// <summary>A requirement the phrase reader cannot express yet: the printed
    /// phrase with its filter written as a static function
    /// (<see cref="Selector.Custom"/>, counted with it). "Another" in the phrase
    /// excludes the source, as in <see cref="Target"/>.</summary>
    public static TargetSpec Matching(
        string phrase, Func<SelectorView, IReadOnlyList<object>> select, int min = 1, int max = 1) =>
        new(Selector.Custom(select), min, max, TargetRules.FromPhrase(phrase)) { Description = phrase };

    /// <summary><see cref="Matching(string, Func{SelectorView, IReadOnlyList{object}}, int, int)"/>
    /// for a filter with a parameter
    /// (<see cref="Selector.Custom{TArgument}"/>).</summary>
    public static TargetSpec Matching<TArgument>(
        string phrase, TArgument argument, Func<SelectorView, TArgument, IReadOnlyList<object>> select,
        int min = 1, int max = 1) =>
        new(Selector.Custom(argument, select), min, max, TargetRules.FromPhrase(phrase)) { Description = phrase };

    /// <summary>A choice among objects an effect has already worked out, raised
    /// as it resolves or as a spell's definition is built
    /// (<see cref="Selector.Objects"/>).</summary>
    public static TargetSpec Among(string phrase, IReadOnlyList<object> objects, int min = 1, int max = 1) =>
        new(Selector.Objects(objects), min, max, TargetRules.FromPhrase(phrase)) { Description = phrase };

    // ---- Builders for the common shapes (the histogram in #4601's PR). Each
    // reads exactly what the phrase says through the one engine reading, so a
    // builder and a template that prints the same phrase agree by construction.

    /// <summary>"target creature".</summary>
    public static TargetSpec Creature() => Target("target creature");

    /// <summary>One creature on the battlefield, represented by a typed filter (CR 115.1d).</summary>
    internal static TargetSpec CreaturePermanent { get; } =
        new(Selector.Permanents(ObjectFilter.Is(Cards.Types.CardType.Creature)), 1, 1, new()) { Description = "target creature" };

    /// <summary>"target creature you control".</summary>
    public static TargetSpec CreatureYouControl() => Target("target creature you control");
    /// <summary>"target creature you don't control".</summary>
    public static TargetSpec CreatureYouDontControl() => Target("target creature you don't control");
    internal static TargetSpec CreaturePermanentYouDontControl { get; } = new(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.OpponentControls), 1, 1, TargetRules.None)
    { Description = "target creature you don't control" };
    /// <summary>"target creature an opponent controls".</summary>
    public static TargetSpec CreatureAnOpponentControls() => Target("target creature an opponent controls");
    /// <summary>"any target" (CR 115.4: a creature, a player, a planeswalker or a battle).</summary>
    public static TargetSpec AnyTarget() => Target("any target");

    /// <summary>A damageable target with one creature type excluded (CR 115.4, 205.3m, 608.2b).</summary>
    internal static TargetSpec AnyTargetExcept(CardSubtype subtype)
    {
        var selector = new DamageTargetExceptSelector(subtype);
        return new(selector, 1, 1, TargetRules.None) { Description = selector.Description };
    }
    /// <summary>"target player".</summary>
    public static TargetSpec Player() => Target("target player");
    /// <summary>"up to one target player" (CR 115.1).</summary>
    internal static TargetSpec UpToOnePlayer() => Target("up to one target player", min: 0, max: 1);
    /// <summary>"Any number of target players" (CR 115.3, 601.2c).</summary>
    internal static TargetSpec AnyNumberOfPlayers { get; } =
        Target("any number of target players", min: 0, max: int.MaxValue);

    /// <summary>"target opponent".</summary>
    public static TargetSpec Opponent() => Target("target opponent");
    /// <summary>"target player or planeswalker".</summary>
    public static TargetSpec PlayerOrPlaneswalker() => Target("target player or planeswalker");
    /// <summary>"target opponent or planeswalker".</summary>
    public static TargetSpec OpponentOrPlaneswalker() => Target("target opponent or planeswalker");
    /// <summary>"target planeswalker".</summary>
    public static TargetSpec Planeswalker() => Target("target planeswalker");
    /// <summary>"target creature or planeswalker".</summary>
    public static TargetSpec CreatureOrPlaneswalker() => Target("target creature or planeswalker");

    internal static TargetSpec CreatureThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Creature), 1, 1, TargetRules.None)
            { Description = "target creature that player controls" };

    internal static TargetSpec LandThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Land), 1, 1, TargetRules.None)
            { Description = "target land that player controls" };

    internal static TargetSpec PlaneswalkerThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Planeswalker), 1, 1, TargetRules.None)
            { Description = "target planeswalker that player controls" };

    internal static TargetSpec CreatureDefendingPlayerControls { get; } =
        new(new DefendingPlayerPermanentSelector(CardType.Creature), 1, 1, TargetRules.None)
            { Description = "target creature defending player controls" };

    internal static TargetSpec UpToOneCreatureDefendingPlayerControls { get; } =
        CreatureDefendingPlayerControls with { Min = 0, Description = "up to one target creature defending player controls" };

    internal static TargetSpec ArtifactThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Artifact), 1, 1, TargetRules.None)
            { Description = "target artifact that player controls" };

    internal static TargetSpec EnchantmentThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Enchantment), 1, 1, TargetRules.None)
            { Description = "target enchantment that player controls" };

    internal static TargetSpec EquipmentThatPlayerControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Artifact, CardSubtype.Equipment), 1, 1, TargetRules.None)
            { Description = "target Equipment that player controls" };

    internal static TargetSpec ArtifactThatOpponentControls { get; } =
        new(new TriggeringPlayerPermanentSelector(CardType.Artifact), 1, 1, TargetRules.None)
            { Description = "target artifact that opponent controls" };

    internal static TargetSpec OpposingNonlandPermanentWithinCastManaValue { get; } = new(
        new CastManaValuePermanentSelector(!ObjectFilter.Is(CardType.Land) & ObjectFilter.AnOpponentControls),
        0, 1, TargetRules.None)
    { Description = "target nonland permanent an opponent controls with mana value no greater than the triggering spell's mana value" };

    /// <summary>One creature or planeswalker the spell or ability's controller doesn't control.</summary>
    internal static TargetSpec CreatureOrPlaneswalkerYouDontControl { get; } = new(
        Selector.Permanents((ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker)) & ObjectFilter.OpponentControls),
        1, 1, TargetRules.None)
    { Description = "target creature or planeswalker you don't control" };

    internal static TargetSpec AnyNumberOfCreaturesOrPlaneswalkers { get; } =
        Target("any number of target creatures and/or planeswalkers", min: 0, max: int.MaxValue);

    /// <summary>Any number of opposing creatures and planeswalkers in one target request (CR 102.2, 107.1c).</summary>
    internal static TargetSpec AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl { get; } = new(
        Selector.Permanents((ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker)) & ObjectFilter.AnOpponentControls),
        0, int.MaxValue, TargetRules.None)
    { Description = "any number of target creatures and/or planeswalkers your opponents control" };

    /// <summary>"target permanent".</summary>
    public static TargetSpec Permanent() => Target("target permanent");
    /// <summary>"target nonland permanent".</summary>
    public static TargetSpec NonlandPermanent() => Target("target nonland permanent");
    /// <summary>"target artifact".</summary>
    public static TargetSpec Artifact() => Target("target artifact");
    /// <summary>"target enchantment".</summary>
    public static TargetSpec Enchantment() => Target("target enchantment");
    /// <summary>"target artifact or enchantment".</summary>
    public static TargetSpec ArtifactOrEnchantment() => Target("target artifact or enchantment");
    /// <summary>"target land".</summary>
    public static TargetSpec Land() => Target("target land");
    /// <summary>"target spell".</summary>
    public static TargetSpec Spell() => Target("target spell");
    /// <summary>"target spell with a single target" (CR 115.9a).</summary>
    public static TargetSpec SpellWithSingleTarget() => Target("target spell with a single target");
    /// <summary>"target creature spell".</summary>
    public static TargetSpec CreatureSpell() => Target("target creature spell");
    /// <summary>"target noncreature spell".</summary>
    public static TargetSpec NoncreatureSpell() => Target("target noncreature spell");

    /// <summary>"up to <paramref name="n"/>" of this spec (CR 115.1d, 601.2c): a minimum of 0.</summary>
    public TargetSpec UpTo(int n) => this with { Min = 0, Max = n, MaximumQuantity = null, CountIsX = false };

    /// <summary>Zero or more targets up to a quantity at announcement (CR 601.2c, 603.3d).</summary>
    public TargetSpec UpTo(QuantityDef maximum) =>
        this with
        {
            Min = 0, Max = int.MaxValue, CountIsX = false,
            MaximumQuantity = maximum ?? throw new ArgumentNullException(nameof(maximum)),
        };

    /// <summary>Exactly <paramref name="n"/> targets ("two target creatures").</summary>
    public TargetSpec Exactly(int n) => this with { Min = n, Max = n, MaximumQuantity = null, CountIsX = false };

    /// <summary>Exactly X distinct targets in this slot (CR 115.3, 601.2b–c).</summary>
    public TargetSpec ExactlyX() =>
        this with { Min = 0, Max = int.MaxValue, MaximumQuantity = null, CountIsX = true };

    internal bool HasConflictingExactCount =>
        CountIsX && (Min != 0 || Max != int.MaxValue || MaximumQuantity is not null);

    /// <summary>"another …" (CR 115.1): the source is not a candidate.</summary>
    public TargetSpec Another() => this with { Rules = Rules with { NotItsSource = true } };

    /// <summary>"any other target" (Arc Trail): not a target of the earlier
    /// requirement <paramref name="requirement"/> (CR 601.2c).</summary>
    public TargetSpec DistinctFrom(int requirement) => this with { Rules = Rules with { DistinctFromRequest = requirement } };

    /// <summary>"target creature that player controls" (Searing Blaze): controlled
    /// by the earlier requirement <paramref name="requirement"/>'s pick (CR 601.2c).</summary>
    public TargetSpec ControlledByPickOf(int requirement) => this with { Rules = Rules with { ControlledByRequest = requirement } };
}

/// <summary>
/// #4601 — the rules on choosing a requirement's targets that are not a property
/// of each object alone (CR 115.1, 601.2c).
/// </summary>
/// <param name="NotItsSource">"another target …": the spell's or ability's own
/// source is not a candidate.</param>
/// <param name="DistinctFromRequest">"any other target": not one of the targets
/// chosen for that earlier requirement (index among the spell's or ability's
/// requirements).</param>
/// <param name="ControlledByRequest">"target creature that player controls":
/// controlled by the player that earlier requirement chose (or that
/// planeswalker's controller).</param>
/// <param name="NotTheEventObject">"target creature you control other than that
/// creature": the permanent a triggered ability's event names is not a candidate
/// (CR 603.3d, 115.1).</param>
public sealed record TargetRules(
    bool NotItsSource = false,
    int? DistinctFromRequest = null,
    int? ControlledByRequest = null,
    bool NotTheEventObject = false)
{
    internal const string OtherThanThatCreature = " other than that creature";

    /// <summary>No rule beyond the filter.</summary>
    public static TargetRules None { get; } = new();

    private static readonly System.Text.RegularExpressions.Regex AnotherRx = new(
        @"\banother\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The rules a printed phrase states: "another" excludes the source,
    /// "other than that creature" the permanent the event names.</summary>
    public static TargetRules FromPhrase(string? phrase)
    {
        var another = AnotherRx.IsMatch(phrase ?? string.Empty);
        var other = phrase?.EndsWith(OtherThanThatCreature, StringComparison.Ordinal) == true;
        return another || other ? new TargetRules(NotItsSource: another, NotTheEventObject: other) : None;
    }
}
