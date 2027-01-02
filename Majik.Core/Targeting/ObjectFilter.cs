using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Targeting;

/// <summary>
/// #4584 — a description of objects by their characteristics, as data: a small
/// expression tree ("other Merfolk creatures you control" is
/// <c>Is(Creature) &amp; Is(Merfolk) &amp; YouControl &amp; Other</c>). It
/// is evaluated against a characteristics view, so inside the layer engine it
/// reads the characteristics as the layers applied so far leave them
/// (CR 613.6, 613.8). Which zone is looked in is the selector's
/// (<see cref="Selector.Permanents"/>, <see cref="Selector.CardsIn"/>).
/// </summary>
public abstract partial record ObjectFilter
{
    private protected ObjectFilter() { }

    /// <param name="scope">The view, the effect's source and "you".</param>
    /// <param name="obj">The object asked about.</param>
    /// <param name="now">Its characteristics in the view.</param>
    public abstract bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now);

    internal virtual bool ReadsModified => false;

    internal bool MatchesCurrent(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
        obj is { FaceDown: true, Zone: ZoneType.Exile }
            ? MatchesFaceDownExile((scope, obj, now), static (filter, state) =>
                filter.Matches(state.scope, state.obj, state.now))
            : Matches(scope, obj, now);

    // CR 406.3a: a test of a missing characteristic gives no answer. Ownership and other facts
    // about the object still answer, including in compound filters.
    internal bool MatchesFaceDownExile<T>(T state, Func<ObjectFilter, T, bool> matches) =>
        ReadFaceDownExile(state, matches) is true;

    private bool? ReadFaceDownExile<T>(T state, Func<ObjectFilter, T, bool> matches)
    {
        switch (this)
        {
            case And(var left, var right):
                var first = left.ReadFaceDownExile(state, matches);
                return first is false ? false : first & right.ReadFaceDownExile(state, matches);
            case Or(var left, var right):
                var either = left.ReadFaceDownExile(state, matches);
                return either is true ? true : either | right.ReadFaceDownExile(state, matches);
            case Not(var inner):
                return !inner.ReadFaceDownExile(state, matches);
            default:
                return (Reads & ~CharacteristicSet.Controller) == 0 ? matches(this, state) : null;
        }
    }

    /// <summary>The characteristics of <c>now</c> the answer depends on: with every one of
    /// them the same, the answer is the same. <see cref="LayerEngine"/> uses it to know that
    /// an effect which changes none of them cannot change what this filter picks (CR 613.8a).
    /// The source and "you" are not characteristics of the object asked about.</summary>
    internal abstract CharacteristicSet Reads { get; }

    internal bool ReadsEntryHistory => this switch
    {
        EnteredThisTurn => true,
        SourceMatches(var condition) => condition.ReadsEntryHistory,
        And(var left, var right) => left.ReadsEntryHistory || right.ReadsEntryHistory,
        Or(var left, var right) => left.ReadsEntryHistory || right.ReadsEntryHistory,
        Not(var inner) => inner.ReadsEntryHistory,
        WithAttached(var filter) => filter.ReadsEntryHistory,
        AttachedToMatching(var host) => host.ReadsEntryHistory,
        ReadAs(_, var filter) => filter.ReadsEntryHistory,
        ReadAsController(var filter) => filter.ReadsEntryHistory,
        YouControlOne(var filter) => filter.ReadsEntryHistory,
        YouControlSeveral(_, var filter) => filter.ReadsEntryHistory,
        AnyOnTheBattlefield(var filter) => filter.ReadsEntryHistory,
        _ => false,
    };

    internal bool CanProjectMana => this switch
    {
        // Payment views do not retain the layer 7b snapshot or project all its writers.
        LiveOnly or BaseSize => false,
        PlayerCount count => !count.Condition.AsksTheEventObject,
        TurnCountAtLeast count => count.CanProject,
        And(var first, var second) => first.CanProjectMana && second.CanProjectMana,
        Or(var first, var second) => first.CanProjectMana && second.CanProjectMana,
        Not(var inner) => inner.CanProjectMana,
        WithAttached(var filter) => filter.CanProjectMana,
        AttachedToMatching(var host) => host.CanProjectMana,
        SourceMatches(var filter) => filter.CanProjectMana,
        ExiledWithIt(var filter) => filter.CanProjectMana,
        YouControlOne(var filter) => filter.CanProjectMana,
        YouControlSeveral(_, var filter) => filter.CanProjectMana,
        AnyOnTheBattlefield(var filter) => filter.CanProjectMana,
        GraveyardQuantity count => count.Condition.Cards.CanProjectMana,
        ReadAs(var player, var filter) => player != PlayerRef.DefendingPlayer && filter.CanProjectMana,
        ReadAsController(var filter) => filter.CanProjectMana,
        _ => true,
    };

    /// <summary>Every object.</summary>
    public static ObjectFilter Any { get; } = new AnyObject();

    /// <summary>An artifact, a legendary object or a Saga (CR 700.6).</summary>
    public static ObjectFilter Historic { get; } = new IsHistoricObject();

    /// <summary>A card with at least one permanent type (CR 110.4a).</summary>
    public static ObjectFilter PermanentCard { get; } = PermanentTypes();

    private static ObjectFilter PermanentTypes()
    {
        var types = CurrentCharacteristics.PermanentCardTypes;
        var filter = Is(types[0]);
        foreach (var type in types[1..]) filter |= Is(type);
        return filter;
    }

    public static ObjectFilter Is(CardType type) => new HasCardType(type);

    public static ObjectFilter Is(CardSubtype subtype) => new HasCardSubtype(subtype);

    public static ObjectFilter Is(CardSupertype supertype) => new HasCardSupertype(supertype);

    public static ObjectFilter Is(ManaColor color) => new HasColor(color);

    /// <summary>"With flying".</summary>
    public static ObjectFilter HasKeyword(string keyword) => new WithKeyword(keyword);

    /// <summary>A battlefield permanent with mana value at least <paramref name="value"/> (CR 202.3).</summary>
    public static ObjectFilter PermanentManaValueAtLeast(int value) => new PermanentManaValue(value, AtLeast: true);

    /// <summary>A battlefield permanent with mana value at most <paramref name="value"/> (CR 202.3).</summary>
    public static ObjectFilter PermanentManaValueAtMost(int value) => new PermanentManaValue(value, AtLeast: false);

    /// <summary>"With mana value 3": a battlefield permanent with exactly that mana value (CR 202.3).</summary>
    public static ObjectFilter PermanentManaValueExactly(int value) => new PermanentManaValue(value, AtLeast: null);

    /// <summary>A card of mana value <paramref name="value"/> or less, in any zone (CR 202.3).</summary>
    public static ObjectFilter CardManaValueAtMost(int value) => new CardManaValue(value);

    /// <summary>"Multicolored": two or more colours as they are now (CR 105.2b).</summary>
    public static ObjectFilter Multicolored { get; } = new ColorsCounted(Several: true);

    /// <summary>"Monocolored": exactly one colour as it is now (CR 105.2a).</summary>
    public static ObjectFilter Monocolored { get; } = new ColorsCounted(Several: false);

    /// <summary>"With mana value 2 or less" of a spell on the stack (CR 202.3, 202.3e).</summary>
    public static ObjectFilter SpellManaValueAtMost(int value) => new SpellManaValue(value, AtLeast: false);

    /// <summary>"With mana value 4 or greater" of a spell on the stack.</summary>
    public static ObjectFilter SpellManaValueAtLeast(int value) => new SpellManaValue(value, AtLeast: true);

    /// <summary>"With mana value 1" of a spell on the stack.</summary>
    public static ObjectFilter SpellManaValueExactly(int value) => new SpellManaValue(value, AtLeast: null);

    /// <summary>"With mana value X" of a spell on the stack, X being the one announced for the spell or ability that targets it
    /// (CR 107.3a, 601.2b).</summary>
    public static ObjectFilter SpellManaValueIsX { get; } = new SpellManaValue(null, AtLeast: null);

    /// <summary>"With mana value X or less" of a spell on the stack.</summary>
    public static ObjectFilter SpellManaValueAtMostX { get; } = new SpellManaValue(null, AtLeast: false);

    /// <summary>"With mana value X or greater" of a spell on the stack.</summary>
    public static ObjectFilter SpellManaValueAtLeastX { get; } = new SpellManaValue(null, AtLeast: true);

    /// <summary>"With power 5 or greater" (CR 208.1): the object's power, through the layers, is at least <paramref name="value"/>.</summary>
    public static ObjectFilter PowerAtLeast(int value) => new PowerCompared(value, AtLeast: true);

    /// <summary>"With power 2 or less" (CR 208.1): the object's power, through the layers, is at most <paramref name="value"/>.</summary>
    public static ObjectFilter PowerAtMost(int value) => new PowerCompared(value, AtLeast: false);

    /// <summary>"With toughness 4 or greater" (CR 208.1): the object's toughness, through the layers, is at least <paramref name="value"/>.</summary>
    public static ObjectFilter ToughnessAtLeast(int value) => new ToughnessCompared(value, AtLeast: true);

    /// <summary>"With toughness 2 or less" (CR 208.1).</summary>
    public static ObjectFilter ToughnessAtMost(int value) => new ToughnessCompared(value, AtLeast: false);

    internal static ObjectFilter PowerLessThanSource { get; } = new LowerPowerThanSource();

    /// <summary>"With greater power than its power" (CR 208.1), "it" being the effect's source: both are creatures and the
    /// object's power is greater than the source's, as they are now (CR 613.4).</summary>
    internal static ObjectFilter PowerGreaterThanSource { get; } = new HigherPowerThanSource();

    /// <summary>"You control": the object's controller is the effect's.</summary>
    public static ObjectFilter YouControl { get; } = new ControlledByYou();

    /// <summary>"You don't control" (CR 109.5), including a teammate's objects.</summary>
    public static ObjectFilter OpponentControls { get; } = new Not(new ControlledByYou());

    /// <summary>CR 102.2–4. The object is controlled by a player on an opposing side.</summary>
    internal static ObjectFilter AnOpponentControls { get; } = new ControlledByAnOpponent();

    // CR 109.5. The same controller terms also qualify spells and abilities on the stack.
    internal static bool MatchesController(ObjectFilter? filter, Player? you, Player? controller) => filter switch
    {
        null => true,
        ControlledByYou => ReferenceEquals(you, controller),
        Not { A: ControlledByYou } => !ReferenceEquals(you, controller),
        ControlledByAnOpponent => you is not null && controller is { IsInGame: true }
            && ContextOpponents.AreOpposed(you, controller),
        _ => throw new ArgumentException("Expected a controller filter.", nameof(filter)),
    };

    /// <summary>"Other": not the effect's source.</summary>
    public static ObjectFilter Other { get; } = new NotTheSource();

    /// <summary>"Tokens" (CR 111.1).</summary>
    public static ObjectFilter Token { get; } = new IsAToken();

    /// <summary>The creature type linked to the source's own choice (CR 607.5a).</summary>
    public static ObjectFilter OfChosenCreatureType { get; } = new HasChosenCreatureType();

    /// <summary>The color linked to the source's own choice (CR 607.2d, 607.5a).</summary>
    public static ObjectFilter OfChosenColor { get; } = new HasChosenColor();

    /// <summary>The suspected designation (CR 701.60).</summary>
    public static ObjectFilter Suspected { get; } = new IsSuspected();

    /// <summary>"Tapped".</summary>
    public static ObjectFilter Tapped { get; } = new IsTappedNow();

    /// <summary>"Monstrous" (CR 701.37b).</summary>
    public static ObjectFilter Monstrous { get; } = new IsMonstrous();

    /// <summary>"Attacking" (CR 508.1k).</summary>
    public static ObjectFilter Attacking { get; } = new IsAttackingNow();

    /// <summary>"Blocked" (CR 509.1h): an attacking creature a creature was declared as a blocker for, whatever happened to that
    /// blocker since.</summary>
    public static ObjectFilter Blocked { get; } = new IsBlockedNow();

    /// <summary>"Named [name]": one of the object's names now is <paramref name="name"/> (CR 201.2a). An object with no name
    /// has no name in common with anything.</summary>
    public static ObjectFilter Named(string name) => new HasName(name);

    /// <summary>"With the same name as it", "it" being the effect's source: they have a name in common now (CR 201.2a), the
    /// source's last known one once it has left (CR 608.2h). A nameless object shares none.</summary>
    public static ObjectFilter SharesNameWithSource { get; } = new SharesTheSourcesName();

    /// <summary>"Whose controller was dealt combat damage by this creature this turn": the turn's record of damage from the
    /// object the effect is of (CR 120.3, 510.2), read through <see cref="Majik.Core.Effects.LiveDefinition.DealtCombatDamageBySource"/>.
    /// A source that left still counts, one that came back is a new object (CR 400.7, 608.2h).</summary>
    public static ObjectFilter ControllerDealtCombatDamageBySource { get; } = new ControllerDealtCombatDamage();

    /// <summary>"Equipped", "enchanted": something that matches <paramref name="attachment"/> is attached to the object
    /// (CR 301.5, 303.4).</summary>
    public static ObjectFilter HasAttached(ObjectFilter attachment) => new WithAttached(attachment);

    /// <summary>Counts matching permanents attached to the candidate (CR 303.4b).</summary>
    public static ObjectFilter HasAttached(ObjectFilter attachment, int atLeast, int? atMost = null) =>
        new WithAttached(attachment) { AtLeast = atLeast, AtMost = atMost };

    // CR 303.4b: an enchanted permanent has an Aura attached to it.
    internal static ObjectFilter Enchanted { get; } = HasAttached(Is(CardSubtype.Aura));

    /// <summary>"During your turn": the active player is the effect's controller.</summary>
    public static ObjectFilter DuringYourTurn { get; } = new InYourTurn();

    /// <summary>"… as long as you haven't cast a spell this turn" (CR 601).</summary>
    public static ObjectFilter YouHaveCastNoSpellThisTurn { get; } = new NoSpellCastByYouThisTurn();

    /// <summary>At least <paramref name="atLeast"/> nonland permanents have entered under your control this turn
    /// (CR 400.7, 110.2).</summary>
    public static ObjectFilter YouHadNonlandEntries(int atLeast) => new NonlandEntriesForYou(atLeast);

    /// <summary>"Your" card of a zone with no controller ("in your graveyard"): you own it.</summary>
    public static ObjectFilter OwnedByYou { get; } = new OwnedByTheController();

    /// <summary>"You control your commander" (CR 903.3): you control a permanent that is a commander you own.</summary>
    public static ObjectFilter YouControlYourCommander => YouControlA(new IsCommander() & OwnedByYou);

    /// <summary>The source has from <paramref name="min"/> to <paramref name="max"/> counters of
    /// <paramref name="kind"/> (a level band, CR 711.2).</summary>
    public static ObjectFilter SourceHasCounters(CounterType kind, int min, int max = int.MaxValue) =>
        new SourceCounters(kind, min, max);

    /// <summary>The object has at least <paramref name="atLeast"/> counters of <paramref name="kind"/> on it, or of any
    /// kind together when no kind is given ("creatures you control with +1/+1 counters
    /// on them"; "it has five or more +1/+1 counters on it").</summary>
    public static ObjectFilter HasCounters(CounterType? kind = null, int atLeast = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atLeast, 1);
        return new WithCounters(kind, atLeast);
    }

    /// <summary>The object the source is attached to ("equipped creature").</summary>
    public static ObjectFilter AttachedHost { get; } = new IsTheAttachedHost();

    /// <summary>"Shares a creature type with" the object the source is attached to.</summary>
    public static ObjectFilter SharesCreatureTypeWithAttachedHost { get; } = new SharesTypeWithHost();

    /// <summary>The effect's source is attached to something ("as long as this
    /// is an Aura", CR 702.103b).</summary>
    public static ObjectFilter SourceAttached { get; } = new SourceIsAttached();

    /// <summary>"As long as your devotion to [colours] is less than n" (CR 700.5):
    /// the mana symbols of those colours among the costs of the permanents you control.</summary>
    public static ObjectFilter YourDevotionBelow(int threshold, params ManaColor[] colors) =>
        new DevotionBelow(threshold, [.. colors]);

    /// <summary>True while you control a permanent that matches
    /// <paramref name="matching"/> ("as long as you control a Forest"), whatever
    /// object is asked about: a condition on the effect's source.</summary>
    public static ObjectFilter YouControlA(ObjectFilter matching) => new YouControlOne(matching);

    /// <summary>True while you control at least <paramref name="count"/> permanents that match
    /// <paramref name="matching"/> ("you control three or more artifacts", CR 109.5), whatever object is asked about.</summary>
    public static ObjectFilter YouControlAtLeast(int count, ObjectFilter matching)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentNullException.ThrowIfNull(matching);
        return new YouControlSeveral(count, matching);
    }

    /// <summary>"Creatures you control have total power 8 or greater" (CR 109.5, 208.1, 107.1b): the powers of the creatures you control,
    /// through the layers, add up to at least <paramref name="atLeast"/>. A power below zero counts as it is, so it takes from the
    /// total. A condition on the player, whatever object is asked about.</summary>
    public static ObjectFilter YouControlTotalPower(int atLeast)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atLeast, 1);
        return new YouControlTotalPowerAtLeast(atLeast);
    }

    /// <summary>"You have max speed" (CR 702.179e): a condition on the player, whatever object is asked about.</summary>
    public static ObjectFilter YouHaveMaxSpeed { get; } = new YouAreAtMaxSpeed();

    /// <summary>"You're poisoned" (CR 122.1f): you have a poison counter. A condition on the player, whatever object is asked about.</summary>
    public static ObjectFilter YouArePoisoned { get; } = new YouHavePoison();

    /// <summary>"You're the monarch" (CR 726): a condition on the player, whatever object is asked about.</summary>
    public static ObjectFilter YouAreTheMonarch { get; } = new YouHoldTheCrown();

    /// <summary>Whether the source's controller has gained the city's blessing (CR 702.131).</summary>
    public static ObjectFilter YouHaveTheCitysBlessing { get; } = new YouHoldTheBlessing();

    /// <summary>You control a creature whose power ties or exceeds every other creature's effective power.</summary>
    public static ObjectFilter YouControlAGreatestPowerCreature { get; } =
        new ControlsGreatest(CardType.Creature, GreatestMeasure.Power);

    /// <summary>You control a permanent of the type whose measure ties or exceeds that of every other one. A condition on the game,
    /// whatever object is asked about, read from the live game only.</summary>
    internal static ObjectFilter YouControlTheGreatest(CardType of, GreatestMeasure by) => new ControlsGreatest(of, by);

    /// <summary>"A library has twenty or fewer cards in it" (CR 401.1): some player still in the game, you or not, has a library of
    /// <paramref name="atMost"/> cards or fewer. A condition on the game, read from the live game only.</summary>
    public static ObjectFilter ALibraryHasAtMost(int atMost)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atMost, 0);
        return new ALibraryIsAtMost(atMost);
    }

    /// <summary>"An opponent was dealt 7 or more damage this turn" (CR 120.3): one opponent of yours was dealt that much in all, by any
    /// sources, combat or not, over the turn, as the game recorded it (after prevention and replacement). Read from the live game only.</summary>
    public static ObjectFilter AnOpponentWasDealtDamage(int atLeast)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atLeast, 1);
        return new AnOpponentWasDealtAtLeast(atLeast);
    }

    /// <summary>"You attacked with three or more creatures this turn" (CR 508.1): you declared that many different creatures as attackers,
    /// in any combat of the turn. Read from the live game only.</summary>
    public static ObjectFilter YouAttackedWithCreatures(int atLeast)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atLeast, 1);
        return new YouDeclaredAtLeastAttackers(atLeast);
    }

    /// <summary>"There is a Mountain on the battlefield", "there's another creature on the battlefield": some permanent of any
    /// player matches <paramref name="matching"/>, whatever object is asked about.</summary>
    public static ObjectFilter OnTheBattlefield(ObjectFilter matching) =>
        new AnyOnTheBattlefield(matching ?? throw new ArgumentNullException(nameof(matching)));

    /// <summary>Read the condition with the named player as "you".</summary>
    internal static ObjectFilter For(PlayerRef who, ObjectFilter condition) =>
        new ReadAs(who, condition ?? throw new ArgumentNullException(nameof(condition)));

    internal sealed record ReadAs(PlayerRef Who, ObjectFilter Condition) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            Who == PlayerRef.DefendingPlayer
                ? throw new InvalidOperationException("The defending player requires an attack declaration.")
                : Condition.Matches(scope with { You = Who }, obj, now);

        internal override CharacteristicSet Reads => Condition.Reads;
    }

    /// <summary>The objects attached to the source ("for each Aura attached to
    /// it", CR 303.4, 301.5).</summary>
    public static ObjectFilter AttachedToSource { get; } = new IsAttachedToTheSource();

    public static ObjectFilter operator &(ObjectFilter a, ObjectFilter b) => new And(a, b);

    public static ObjectFilter operator |(ObjectFilter a, ObjectFilter b) => new Or(a, b);

    public static ObjectFilter operator !(ObjectFilter a) => new Not(a);

    internal sealed record AnyObject : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => true;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record HasCardType(CardType Type) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Types.Contains(Type);
        internal override CharacteristicSet Reads => CharacteristicSet.Types;
    }

    internal sealed record HasChosenCreatureType : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.IndexOf(scope.Source) is var index and >= 0
            && scope.View.Board.Objects[index].ChosenCreatureType is { } type && now.Subtypes.Contains(type);
        internal override CharacteristicSet Reads => CharacteristicSet.Subtypes;
    }

    internal sealed record HasChosenColor : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.IndexOf(scope.Source) is var index and >= 0
            && scope.View.Board.Objects[index].ChosenColor is { } color && now.Colors.Contains(color);
        internal override CharacteristicSet Reads => CharacteristicSet.Colors;
    }

    internal sealed record IsSuspected : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Suspected;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record HasCardSubtype(CardSubtype Subtype) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Subtypes.Contains(Subtype);
        internal override CharacteristicSet Reads => CharacteristicSet.Subtypes;
    }

    internal sealed record GraveyardQuantity(ConditionDef.GraveyardCount Condition) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            (!scope.View.Board.IsManaProjection || Condition.Measure.CanProjectMana(scope.View.Board))
            && Condition.Meets(scope, obj.Ref);

        [DefinitionDerived("The constructor captures the graveyard measure's characteristic reads.")]
        internal override CharacteristicSet Reads { get; } = Condition?.Measure.Reads ?? CharacteristicSet.None;
    }

    internal sealed record IsHistoricObject : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            HistoricCharacteristics.Matches(now);

        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Supertypes | CharacteristicSet.Subtypes;
    }

    internal sealed record HasCardSupertype(CardSupertype Supertype) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Supertypes.Contains(Supertype);
        internal override CharacteristicSet Reads => CharacteristicSet.Supertypes;
    }

    internal sealed record HasColor(ManaColor Color) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Colors.Contains(Color);
        internal override CharacteristicSet Reads => CharacteristicSet.Colors;
    }

    internal sealed record WithKeyword(string Keyword) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.HasKeyword(Keyword);
        internal override CharacteristicSet Reads => CharacteristicSet.Abilities;
    }

    /// <param name="Value">The number compared with.</param>
    /// <param name="AtLeast">True for "or greater", false for "or less", null for exactly the number.</param>
    internal sealed record PermanentManaValue(int Value, bool? AtLeast) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.Zone == ZoneType.Battlefield && Includes(now.ManaValue);

        internal bool Includes(int manaValue) => AtLeast switch
        {
            true => manaValue >= Value,
            false => manaValue <= Value,
            null => manaValue == Value,
        };

        internal override CharacteristicSet Reads => CharacteristicSet.ManaCost;
    }

    internal sealed record CardManaValue(int AtMost) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.ManaValue <= AtMost;

        internal override CharacteristicSet Reads => CharacteristicSet.ManaCost;
    }

    internal sealed record ColorsCounted(bool Several) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            var colors = 0;
            foreach (var color in Colors)
                if (now.Colors.Contains(color)) colors++;
            return Includes(colors);
        }

        internal bool Includes(int colors) => Several ? colors > 1 : colors == 1;

        // CR 105.1: the five colours.
        internal static readonly ManaColor[] Colors =
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

        internal override CharacteristicSet Reads => CharacteristicSet.Colors;
    }

    internal sealed record PowerCompared(int Value, bool AtLeast) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            (obj.Zone != ZoneType.Battlefield || now.Types.Contains(CardType.Creature))
            && now.Power is { } power && Includes(power);

        internal bool Includes(int power) => AtLeast ? power >= Value : power <= Value;

        // CR 208.3: a noncreature permanent has no power, even if its printed card does.
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power;
    }

    internal sealed record ToughnessCompared(int Value, bool AtLeast) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            (obj.Zone != ZoneType.Battlefield || now.Types.Contains(CardType.Creature))
            && now.Toughness is { } toughness && (AtLeast ? toughness >= Value : toughness <= Value);

        // CR 208.3: a noncreature permanent has no toughness, even if its printed card does.
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Toughness;
    }

    internal sealed record BaseSize(int Power, int Toughness) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.IsPresentOnBattlefield && now.Is(CardType.Creature) && scope.View.HasBaseSize(obj.Ref, Power, Toughness);

        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power | CharacteristicSet.Toughness;
    }

    internal sealed record PowerEqualsToughness : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            now.Types.Contains(CardType.Creature) && now.Power is { } power && now.Toughness == power;

        // CR 208.1, 208.3: the comparison uses the creature's current power and toughness.
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power | CharacteristicSet.Toughness;
    }

    internal sealed record LowerPowerThanSource : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            now.Types.Contains(CardType.Creature) && now.Power is { } power
            && scope.View.TryGet(scope.Source, out var source) && source.Types.Contains(CardType.Creature)
            && source.Power is { } sourcePower && power < sourcePower;

        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power;
    }

    internal sealed record HigherPowerThanSource : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            now.Types.Contains(CardType.Creature) && now.Power is { } power
            && scope.View.TryGet(scope.Source, out var source) && source.Types.Contains(CardType.Creature)
            && source.Power is { } sourcePower && power > sourcePower;

        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power;
    }

    internal sealed record ControlledByYou : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Controller == scope.You;
        internal override CharacteristicSet Reads => CharacteristicSet.Controller;
    }

    internal sealed record ControlledByAnOpponent : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.IsOpposingController(scope.You, now.Controller);

        internal override CharacteristicSet Reads => CharacteristicSet.Controller;
    }

    /// <summary>The mana value of a spell on the stack against a number, or against the announced X when it is null
    /// (<see cref="SpellSelector"/>). A spell is no object of a characteristics view.</summary>
    internal sealed record SpellManaValue(int? Value, bool? AtLeast) : LiveOnly
    {
        internal bool Includes(int manaValue, int bound) => AtLeast switch
        {
            true => manaValue >= bound,
            false => manaValue <= bound,
            null => manaValue == bound,
        };
    }

    internal sealed record NotTheSource : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Ref != scope.Source;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    private static Seq<ObjectFilter> Flatten(ObjectFilter value, Func<ObjectFilter, (ObjectFilter Left, ObjectFilter Right)?> split)
    {
        var operands = new List<ObjectFilter>();
        while (split(value) is { } pair)
        {
            operands.Add(pair.Right);
            value = pair.Left;
        }
        operands.Add(value);
        operands.Reverse();
        return new(operands);
    }

    internal sealed record And(
        [property: DefinitionDerived("Recovered by folding the left spine.")] ObjectFilter A,
        [property: DefinitionDerived("Recovered by folding the left spine.")] ObjectFilter B) : ObjectFilter
    {
        // A same-kind right operand stays nested, so different associations retain different text.
        [DefinitionMember]
        private Seq<ObjectFilter> Operands => Flatten(this, static item => item is And pair ? (pair.A, pair.B) : null);

        [DefinitionConstructor]
        private static And FromDefinition(Seq<ObjectFilter> operands) =>
            operands.Count >= 2
                ? (And)operands.Aggregate((left, right) => new And(left, right))
                : throw new ArgumentException("A filter needs at least two operands.", nameof(operands));


        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            A.Matches(scope, obj, now) && B.Matches(scope, obj, now);
        internal override CharacteristicSet Reads => A.Reads | B.Reads;
        internal override bool ReadsModified => A.ReadsModified || B.ReadsModified;
    }

    internal sealed record Or(
        [property: DefinitionDerived("Recovered by folding the left spine.")] ObjectFilter A,
        [property: DefinitionDerived("Recovered by folding the left spine.")] ObjectFilter B) : ObjectFilter
    {
        // A same-kind right operand stays nested, so different associations retain different text.
        [DefinitionMember]
        private Seq<ObjectFilter> Operands => Flatten(this, static item => item is Or pair ? (pair.A, pair.B) : null);

        [DefinitionConstructor]
        private static Or FromDefinition(Seq<ObjectFilter> operands) =>
            operands.Count >= 2
                ? (Or)operands.Aggregate((left, right) => new Or(left, right))
                : throw new ArgumentException("A filter needs at least two operands.", nameof(operands));


        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            A.Matches(scope, obj, now) || B.Matches(scope, obj, now);
        internal override CharacteristicSet Reads => A.Reads | B.Reads;
        internal override bool ReadsModified => A.ReadsModified || B.ReadsModified;
    }

    internal sealed record Not(ObjectFilter A) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => !A.Matches(scope, obj, now);
        internal override CharacteristicSet Reads => A.Reads;
        internal override bool ReadsModified => A.ReadsModified;
    }

    /// <summary>CR 607.2a — "a card exiled with it is a <paramref name="Card"/>".</summary>
    internal sealed record ExiledWithIt(ObjectFilter Card) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            LinkedExileRead.Last(scope, obj, Card) is not null;

        internal override CharacteristicSet Reads => Card.Reads;
    }

    internal sealed record IsAToken : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.IsToken;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>CR 700.9: a counter, Equipment, or an Aura its controller controls.</summary>
    internal sealed record IsModified : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.Counters.Any(counter => counter.Count > 0)
            || (scope.ModifiedByAttachment ?? ModifiedHosts(scope.View)).Contains(obj.Ref);

        internal static HashSet<ObjectRef> ModifiedHosts(CharacteristicsView view)
        {
            var modified = new HashSet<ObjectRef>();
            foreach (var index in view.Board.ExistingBattlefield())
            {
                if (view.Board.Objects[index].AttachedTo is not { } host || !view.TryGet(host, out var bearer)) continue;
                var attachment = view.Row(index);
                if (attachment.Subtypes.Contains(CardSubtype.Equipment)
                    || attachment.Subtypes.Contains(CardSubtype.Aura) && attachment.Controller == bearer.Controller)
                    modified.Add(host);
            }
            return modified;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.Subtypes | CharacteristicSet.Controller;
        internal override bool ReadsModified => true;
    }

    internal sealed record IsTransformed : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Transformed;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsMonstrous : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Monstrous;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>The price of <paramref name="Keyword"/> was paid for the permanent (CR 702.109a, 702.152a).</summary>
    internal sealed record PricePaidWas(AlternativePriceKeyword Keyword) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.PricePaid == Keyword;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsTappedNow : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Tapped;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>CR 400.7, 702.26d. The current permanent's battlefield entry this turn.</summary>
    internal sealed record EnteredThisTurn(bool SpellsOutBattlefield = false) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.EnteredThisTurn;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>CR 611.3a. The effect's source satisfies the condition independently of its recipients.</summary>
    internal sealed record SourceMatches(ObjectFilter Condition) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.Source) is { } source && SourceSelector.Admits(Condition, scope, source);

        internal override CharacteristicSet Reads => Condition.Reads;
    }

    internal sealed record IsAttackingNow : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Attacking;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record Blocking : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Blocking;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsAttackingAlone : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.AttackingAlone;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record BlocksSource : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.BlockedAttackers.Contains(scope.Source);
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsCommander : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Commander;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>A creature attacking without a blocker after declarations (CR 509.1h).</summary>
    public static ObjectFilter Unblocked { get; } = new IsUnblockedNow();

    internal sealed record IsUnblockedNow : LiveOnly;

    internal sealed record IsBlockedNow : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Blocked;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record HasName(string Name) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => now.Names.Has(Name);
        internal override CharacteristicSet Reads => CharacteristicSet.Name;
    }

    internal sealed record SharesTheSourcesName : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            now.Names.Shares(scope.View.NamesOf(scope.Source));

        internal override CharacteristicSet Reads => CharacteristicSet.Name;
    }

    internal sealed record WithAttached(ObjectFilter Attachment) : ObjectFilter
    {
        public int AtLeast { get; init; } = 1;
        public int? AtMost { get; init; }

        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            var count = 0;
            foreach (var index in scope.View.Board.AttachmentsOf(obj.Ref))
            {
                if (!Attachment.Matches(scope, scope.View.Board.Objects[index], scope.View.Row(index))) continue;
                count++;
                if (AtMost is null && count >= AtLeast) return true;
                if (count > AtMost) return false;
            }
            return count >= AtLeast;
        }

        // What it reads is read of the attachments: an effect that changes one of those may change the answer (CR 613.8a).
        internal override CharacteristicSet Reads => Attachment.Reads;
    }

    internal sealed record ExactPt(int Power, int Toughness) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            now.Types.Contains(CardType.Creature) && now.Power == Power && now.Toughness == Toughness;
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power | CharacteristicSet.Toughness;
    }

    internal sealed record InYourTurn : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.ActivePlayer is { } active && active == scope.You;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record InAnotherTurn : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.ActivePlayer is { } active && active != scope.You;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record NoSpellCastByYouThisTurn : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { SpellsCastThisTurn: 0 };

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record NonlandEntriesForYou(int AtLeast) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { } you && you.NonlandEntriesThisTurn >= AtLeast;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record OwnedByTheController : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) => obj.Owner == scope.You;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record SourceCounters(CounterType Kind, int Min, int Max) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            var count = scope.View.Board.Find(scope.Source)?.CountOf(Kind) ?? 0;
            return count >= Min && count <= Max;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record WithCounters(CounterType? Kind, int AtLeast = 1) : ObjectFilter
    {
        internal bool Includes(CounterCollection counters)
        {
            if (Kind is { } kind) return counters.Count(kind) >= AtLeast;
            if (AtLeast == 1) return counters.All.Count != 0;
            // The collection only stores positive counts.
            var remaining = AtLeast;
            foreach (var count in counters.All.Values)
            {
                remaining -= count;
                if (remaining <= 0) return true;
            }
            return false;
        }

        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            if (Kind is { } kind) return obj.CountOf(kind) >= AtLeast;
            if (obj.Counters.IsDefaultOrEmpty) return false;
            var total = 0;
            foreach (var counter in obj.Counters) total += counter.Count;
            return total >= AtLeast;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsTheAttachedHost : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.Source)?.AttachedTo == obj.Ref;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record SharesTypeWithHost : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            if (scope.View.Board.Find(scope.Source)?.AttachedTo is not { } host || scope.View.Board.Find(host) is null) return false;
            return Majik.Core.Effects.CreatureTypes.Share(now.Subtypes, scope.View[host].Subtypes);
        }

        internal override CharacteristicSet Reads => CharacteristicSet.Subtypes;
    }

    internal sealed record SourceIsAttached : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.Source)?.AttachedTo is not null;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record YouControlOne(ObjectFilter Matching) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            foreach (var index in scope.View.Board.ExistingBattlefield())
            {
                var row = scope.View.Row(index);
                if (row.Controller == scope.You && Matching.Matches(scope, scope.View.Board.Objects[index], row)) return true;
            }
            return false;
        }

        internal override CharacteristicSet Reads => Matching.Reads | CharacteristicSet.Controller;
    }

    internal sealed record YouControlSeveral(int Count, ObjectFilter Matching) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            var found = 0;
            foreach (var index in scope.View.Board.ExistingBattlefield())
            {
                var row = scope.View.Row(index);
                if (row.Controller == scope.You && Matching.Matches(scope, scope.View.Board.Objects[index], row) && ++found >= Count)
                    return true;
            }
            return false;
        }

        internal override CharacteristicSet Reads => Matching.Reads | CharacteristicSet.Controller;
    }

    internal sealed record YouControlTotalPowerAtLeast(int AtLeast) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            long total = 0;
            foreach (var index in scope.View.Board.ExistingBattlefield())
            {
                var row = scope.View.Row(index);
                if (row.Controller == scope.You && row.Types.Contains(CardType.Creature) && row.Power is { } power) total += power;
            }
            return total >= AtLeast;
        }

        // CR 208.3: only a creature has a power to add; the sum reads whose they are, what they are and how strong.
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Power | CharacteristicSet.Controller;
    }

    internal sealed record YouHavePoison : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { Poisoned: true };

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record YouHoldTheBlessing : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { CitysBlessing: true };

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record YouHoldTheCrown : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { Monarch: true };

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>A condition about the game as it is (hands, libraries) or as the turn went (damage, attackers) that the layer engine's board does
    /// not hold: only <see cref="Majik.Core.Effects.LiveDefinition"/> reads it at the moment a condition or target asks.</summary>
    internal abstract record LiveOnly : ObjectFilter
    {
        public sealed override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            throw new NotSupportedException($"{GetType().Name} reads the live game and cannot run in a layer pass.");

        internal sealed override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record ControlsGreatest(CardType Of, GreatestMeasure By) : LiveOnly;

    /// <summary>The object currently in a graveyard arrived from this zone during the current turn (CR 400.7).</summary>
    internal sealed record GraveyardArrival(ZoneType Origin) : LiveOnly;

    internal sealed record ALibraryIsAtMost(int AtMost) : LiveOnly;

    internal sealed record AnOpponentWasDealtAtLeast(int AtLeast) : LiveOnly;

    internal sealed record ControllerDealtCombatDamage : LiveOnly;

    internal sealed record AnyOpponentWith(ObjectFilter Condition) : LiveOnly;

    internal sealed record LiveLifeGainedAtLeast(int Minimum) : LiveOnly;

    internal sealed record YouDeclaredAtLeastAttackers(int AtLeast) : LiveOnly;

    internal sealed record AnyOnTheBattlefield(ObjectFilter Matching) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            foreach (var index in scope.View.Board.ExistingBattlefield())
                if (Matching.Matches(scope, scope.View.Board.Objects[index], scope.View.Row(index))) return true;
            return false;
        }

        internal override CharacteristicSet Reads => Matching.Reads;
    }

    internal sealed record YouAreAtMaxSpeed : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            scope.View.Board.Find(scope.You) is { MaxSpeed: true };

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record IsAttachedToTheSource : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            obj.AttachedTo == scope.Source;

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal static ObjectFilter UnspentBelow(ManaColor? color, int threshold, ManaColor? relativeTo = null) =>
        new UnspentManaBelow(new Quantity.UnspentMana(color), threshold,
            relativeTo is { } other ? new Quantity.UnspentMana(other) : null);

    internal sealed record UnspentManaBelow(Quantity.UnspentMana Amount, int Threshold, Quantity.UnspentMana? Relative) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            (long)Amount.Evaluate(scope, obj.Ref) - (Relative?.Evaluate(scope, obj.Ref) ?? 0) < Threshold;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record DevotionBelow(int Threshold, ImmutableArray<ManaColor> Colors) : ObjectFilter
    {
        public bool Equals(DevotionBelow? other) => other is not null && Threshold == other.Threshold
            && Colors.IsDefault == other.Colors.IsDefault && (Colors.IsDefault || Colors.SequenceEqual(other.Colors));

        public override int GetHashCode() => HashCode.Combine(Threshold, Colors.IsDefault ? -1 : Colors.Length);

        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            Game.Devotion.To(scope, Colors.AsSpan()) < Threshold;

        internal override CharacteristicSet Reads => CharacteristicSet.ManaCost | CharacteristicSet.Controller;
    }
}
