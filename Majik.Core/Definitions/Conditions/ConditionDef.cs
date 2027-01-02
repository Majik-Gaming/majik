using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>What <see cref="ConditionDef.YouControlGreatest"/> compares (CR 202.3, 208.1).</summary>
public enum GreatestMeasure
{
    Power,
    Toughness,
    ManaValue,
}

/// <summary>A condition printed on a card, as data: what an "if", a Case's "To solve" or a restriction's "unless" asks
/// (CR 603.4, 720.3a, 604.1). It reads the game as it is when asked.
/// <para>A condition takes no side: it is judged for one object, the creature or permanent the line speaks about, with
/// that object's controller as "you" (CR 109.5). No attacker or blocker is part of it. <see cref="AsFilter"/> is the
/// condition itself, so a rule asks it wherever it asks a filter; one about another player asks it with that player as
/// "you".</para></summary>
public abstract partial record ConditionDef : IDefinitionData
{
    private ConditionDef() { }

    /// <summary>The condition as a filter over the judged object. A filter about "you control" or "you have" answers
    /// the same whatever object it is asked about.</summary>
    internal abstract ObjectFilter AsFilter();

    /// <summary>Asked as an effect resolves (CR 608.2c): "you" is the controller of the resolving ability, and the source, as it is or as it
    /// left (CR 400.7), only anchors the read. False with no source.</summary>
    internal virtual bool Holds(EffectContext context) =>
        context.SourceCard is { } source
        && LiveDefinition.Matches(AsFilter(), context.Scope with { SourceHasLeft = context.SourceHasLeft }, source);

    internal virtual bool Holds(Permanent source, Player you) =>
        LiveDefinition.Matches(AsFilter(), new LiveScope(source, you, source.ActiveEffects), source);

    internal virtual bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) => Holds(source, you);

    /// <summary>Whether the condition asks something of the object the ability is from (its power, its counters, what is
    /// attached to it, whether it attacks alone), and not only of the players and the battlefield. Such a condition is read
    /// from the live card, which is not what it was as it last existed once it has left (CR 113.7a, 608.2h); a trigger's "if"
    /// reads the live card only where no last known information is needed, so a family refuses these (#6301 step 1).</summary>
    internal virtual bool AsksTheSource => false;

    /// <summary>Whether the condition asks a fact of the attack declaration that made a firing, which only an attack
    /// trigger carries. A reader of any other line leaves it unread.</summary>
    internal virtual bool AsksTheAttack => false;

    /// <summary>Whether the condition needs the particular object named by a trigger event (CR 603.2, 603.4).</summary>
    internal virtual bool AsksTheEventObject => false;

    /// <summary>Whether the condition has a meaning for a player alone, with no permanent: it asks about players, their zones
    /// and the battlefield, and nothing of an object the ability is from. A kind says so itself; one that does not is refused
    /// where only a player can be asked (<see cref="HoldsFor"/>).</summary>
    internal virtual bool AsksOnlyPlayers => false;

    /// <summary>Asked of a player who is casting <paramref name="spell"/> (CR 601.2b), which is no permanent yet; only a kind that
    /// <see cref="AsksOnlyPlayers"/> can be asked, and none of those reads the object.</summary>
    internal virtual bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) =>
        AsksOnlyPlayers
            ? LiveDefinition.Matches(AsFilter(), new LiveScope(null, you, you.Game?.Services.Effects) { ProposedSpell = spell }, spell)
            : throw new NotSupportedException($"{GetType().Name} cannot be judged for a player alone.");

    /// <summary>Bind the filter once. At the event and at resolution, read it with the firing's controller and source object
    /// (CR 603.3a, 603.4, 109.5). A source that left and returned is a new object and counts as "another" (CR 400.7).</summary>
    internal virtual Func<TriggeredAbility, bool> BindTriggerCheck()
    {
        var filter = AsFilter();
        return firing =>
        {
            if (firing.Source is not Permanent source) return false;
            var left = firing.SourceObject is { } named && named.CardId == source.Ref.CardId && named != source.Ref;
            return LiveDefinition.Matches(filter, new LiveScope(source, firing.Controller, source.ActiveEffects, SourceHasLeft: left), source);
        };
    }

    /// <summary>CR 400.7d, 603.4, 702.33e. The spell that became this permanent paid its printed kicker.</summary>
    public sealed record SourceWasKicked(string LinkedCardName) : ConditionDef
    {
        public int? KickerIndex { get; init; }
        public string? KickerPrice { get; init; }
        public int? ExactCount { get; init; }
        public string? Pronoun { get; init; }

        public OptionalPriceKind? LinkedPrice { get; init; }

        internal bool Matches(KickerChoices choices, bool bargained = false) => LinkedPrice == OptionalPriceKind.Bargain
            ? bargained : KickerIndex is { } index ? choices.At(index) > 0
            : ExactCount is { } count ? choices.Total == count : choices.Total > 0;

        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Kicker is checked for the exact source of the ability.");

        internal override bool Holds(EffectContext context) => context.Source is Card source
            && WasKicked(source, context.Resolution.SourceObject);

        internal override bool Holds(Permanent source, Player you) => WasKicked(source, source.Ref);

        internal override bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            entry.FromZone == Zones.ZoneType.Stack && Holds(source, you);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.Source is Card source && WasKicked(source, firing.SourceObject);

        private bool WasKicked(Card source, ObjectRef? reference)
        {
            if (source.PrintedName != LinkedCardName || reference is not { } named || named.CardId != source.Ref.CardId)
                return false;
            if (named == source.Ref) return Matches(source.Kicks, source.WasBargained);
            if (source.Memory?.Of(named) is not IObjectView departed) return false;
            return Matches(departed.Cast.Kicks, departed.Cast.WasBargained);
        }
    }

    /// <summary>CR 400.7d, 603.4, 109.5. The ability's controller cast the spell that became its source.</summary>
    public sealed record SourceWasCastByYou : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The caster is checked for the exact source of the ability.");

        internal override bool Holds(EffectContext context) => context.Source is Card source
            && ObjectViews.CasterOf(source, context.Resolution.SourceObject) == context.Controller.Id;

        internal override bool Holds(Permanent source, Player you) => ObjectViews.CasterOf(source, source.Ref) == you.Id;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => firing.Source is Card source
                && ObjectViews.CasterOf(source, firing.SourceObject) == firing.Controller.Id;
    }

    /// <summary>CR 702.174b, 400.7d. The spell that became this permanent had a promised recipient.</summary>
    public sealed record GiftWasPromised : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("A Gift promise is a choice of the exact entering object.");

        internal override bool Holds(EffectContext context) => context.Source is Card source
            && source.PermanentGiftRecipientOn(context.Resolution.SourceObject) is not null;

        internal override bool Holds(Permanent source, Player you) => source.PermanentGiftRecipientOn(source.Ref) is not null;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => firing.Source is Card source && source.PermanentGiftRecipientOn(firing.SourceObject) is not null;
    }

    /// <summary>CR 603.4, 607.2a. The ability's own source has a card still exiled under the same set of linked abilities.</summary>
    public sealed record HasLinkedExiledCards : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Linked exile is checked for the exact source of the ability.");

        internal override bool Holds(EffectContext context) => context.Source is Card source
            && context.Resolution.SourceObject is { } named && source.HasCardsExiledBy(named, context.Resolution.CopyEffect);

        internal override bool Holds(Permanent source, Player you) => source.HasCardsExiledBy(source.Ref, source.ActiveCopyEffect);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => firing.Source is Card source
                && firing.SourceObject is { } named && source.HasCardsExiledBy(named, firing.CopyEffect);
    }

    /// <summary>CR 702.179e. “You have max speed.”</summary>
    public sealed record MaxSpeed : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.YouHaveMaxSpeed;
    }

    /// <summary>"You're poisoned" (CR 122.1f): a poison counter. Also asked of the defending player.</summary>
    public sealed record YouArePoisoned : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.YouArePoisoned;
    }

    /// <summary>"You're the monarch" (CR 726). Also asked of the defending player.</summary>
    public sealed record YouAreTheMonarch : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.YouAreTheMonarch;
    }

    /// <summary>"You control your commander" (CR 903.3): a permanent you control is a commander and you own it.</summary>
    public sealed record YouControlYourCommander : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlYourCommander;
    }

    /// <summary>"Two or more nonland permanents entered the battlefield under your control this turn" (CR 400.7, 110.2):
    /// at least <paramref name="AtLeast"/> entries, each judged by whose control it entered under and its types as it
    /// entered. What has since left or changed controller still counts.</summary>
    public sealed record NonlandPermanentsEnteredUnderYourControl(int AtLeast) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public int AtLeast { get; } = AtLeast >= 1 ? AtLeast : throw new ArgumentOutOfRangeException(nameof(AtLeast));

        internal override ObjectFilter AsFilter() => ObjectFilter.YouHadNonlandEntries(AtLeast);
    }

    /// <summary>"There is a Mountain on the battlefield", "there's another creature on the battlefield": some permanent of any
    /// player matches <paramref name="Filter"/>. <paramref name="Contracted"/> is the printed "there's".</summary>
    public sealed record ThereIsOnTheBattlefield(ObjectFilter Filter, bool Contracted) : ConditionDef
    {
        internal override bool AsksTheSource => LiveDefinition.ReadsTheSource(Filter);

        internal override bool AsksOnlyPlayers => LiveDefinition.NeedsNoSource(Filter);

        internal override ObjectFilter AsFilter() => ObjectFilter.OnTheBattlefield(Filter);
    }

    /// <summary>"You control three or more artifacts."</summary>
    public sealed record YouControlAtLeast(int Count, ObjectFilter Filter) : ConditionDef
    {
        internal override bool AsksTheSource => LiveDefinition.ReadsTheSource(Filter);

        internal override bool AsksOnlyPlayers => LiveDefinition.NeedsNoSource(Filter);

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlAtLeast(Count, Filter);
    }

    /// <summary>"Creatures you control have total power 8 or greater" (CR 109.5, 107.1b): the powers of the creatures you control, through
    /// the layers, add up to <paramref name="AtLeast"/> or more. A negative power takes from the total.</summary>
    public sealed record CreaturesYouControlTotalPower(int AtLeast) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public int AtLeast { get; } = AtLeast >= 1 ? AtLeast : throw new ArgumentOutOfRangeException(nameof(AtLeast));

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlTotalPower(AtLeast);
    }

    /// <summary>"You control the artifact with the greatest mana value or tied for the greatest mana value": among all permanents of type
    /// <paramref name="Of"/> on the battlefield, one of yours has the greatest <paramref name="By"/>. False when there is none.</summary>
    public sealed record YouControlGreatest(CardType Of, GreatestMeasure By) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public CardType Of { get; } = Of;

        // Only a creature has power and toughness (CR 208.3).
        public GreatestMeasure By { get; } = By == GreatestMeasure.ManaValue || Of == CardType.Creature
            ? By : throw new ArgumentException($"A permanent is compared by {By} only among creatures.", nameof(By));

        [DefinitionDerived("The initializer builds the filter from Of and By.")]
        private readonly ObjectFilter _filter = ObjectFilter.YouControlTheGreatest(Of, By);

        internal override ObjectFilter AsFilter() => _filter;
    }

    /// <summary>"A library has twenty or fewer cards in it" (CR 401.1): the library of some player still in the game, yours or not, holds
    /// <paramref name="AtMost"/> cards or fewer.</summary>
    public sealed record ALibraryHasAtMost(int AtMost) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public int AtMost { get; } = AtMost >= 1 ? AtMost : throw new ArgumentOutOfRangeException(nameof(AtMost));

        internal override ObjectFilter AsFilter() => ObjectFilter.ALibraryHasAtMost(AtMost);
    }

    /// <summary>"An opponent was dealt 7 or more damage this turn" (CR 120.3): the damage the turn's record holds for one opponent of yours,
    /// from any sources, adds up to <paramref name="AtLeast"/> or more. Damage to a permanent is no player's.</summary>
    public sealed record AnOpponentWasDealtDamage(int AtLeast) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public int AtLeast { get; } = AtLeast >= 1 ? AtLeast : throw new ArgumentOutOfRangeException(nameof(AtLeast));

        internal override ObjectFilter AsFilter() => ObjectFilter.AnOpponentWasDealtDamage(AtLeast);
    }

    /// <summary>"You attacked with three or more creatures this turn" (CR 508.1): you declared <paramref name="Creatures"/> different creatures
    /// or more as attackers, in the turn's combats together. One put onto the battlefield attacking was never declared (CR 508.4).</summary>
    public sealed record YouAttackedWithAtLeast(int Creatures) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        public int Creatures { get; } = Creatures >= 1 ? Creatures : throw new ArgumentOutOfRangeException(nameof(Creatures));

        internal override ObjectFilter AsFilter() => ObjectFilter.YouAttackedWithCreatures(Creatures);
    }

    /// <summary>"You control a Vampire", "you control another Giant": <paramref name="Filter"/> names the permanent,
    /// with "another" as part of it (CR 109.5). <paramref name="ArticleEach"/> is the printed "a Knight or a Soldier",
    /// where each alternative has its article.</summary>
    public sealed record YouControl(ObjectFilter Filter, bool ArticleEach = false) : ConditionDef
    {
        internal override bool AsksTheSource => LiveDefinition.ReadsTheSource(Filter);

        internal override bool AsksOnlyPlayers => LiveDefinition.NeedsNoSource(Filter);

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlA(Filter);
    }

    /// <summary>"You control no other creatures": <paramref name="Filter"/> is the "other creature" there is none of.</summary>
    public sealed record YouControlNone(ObjectFilter Filter) : ConditionDef
    {
        internal override bool AsksTheSource => LiveDefinition.ReadsTheSource(Filter);

        internal override bool AsksOnlyPlayers => LiveDefinition.NeedsNoSource(Filter);

        internal override ObjectFilter AsFilter() => !ObjectFilter.YouControlA(Filter);
    }

    /// <summary>"It's equipped", "it's enchanted": an <paramref name="Attachment"/> is attached to it (CR 301.5, 303.4b).</summary>
    public sealed record HasAttached(CardSubtype Attachment) : ConditionDef
    {
        public bool SaysThisCreature { get; init; }
        public int AtLeast { get; init; } = 1;
        public int? AtMost { get; init; }

        internal override bool AsksTheSource => true;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
        {
            if (firing.Source is not Card source || firing.SourceView(source).Status is not { } status) return false;
            if (AtLeast == 1 && AtMost is null)
                return status.Attachments.Any(attachment => CurrentCharacteristics.HasSubtype(attachment, Attachment));
            var count = status.Attachments.Count(attachment => CurrentCharacteristics.HasSubtype(attachment, Attachment));
            return count >= AtLeast && (AtMost is null || count <= AtMost);
        };

        internal override ObjectFilter AsFilter() => ObjectFilter.HasAttached(ObjectFilter.Is(Attachment), AtLeast, AtMost);
    }

    /// <summary>"Its power is 6 or greater", "her power is 1 or less" (CR 208.1, 613.4). <paramref name="Whose"/> is the
    /// printed pronoun.</summary>
    public sealed record PowerIs(string Whose, int Value, bool AtLeast) : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() => AtLeast ? ObjectFilter.PowerAtLeast(Value) : ObjectFilter.PowerAtMost(Value);
    }

    /// <summary>A count of one kind of counter on the source (CR 122.1, 603.4, 608.2h).</summary>
    public abstract record SelfCounterThreshold : ConditionDef
    {
        internal SelfCounterThreshold(CounterType kind) => Kind = kind;

        public CounterType Kind { get; init; }

        internal override bool AsksTheSource => true;

        internal abstract bool Meets(int count);

        internal override bool Holds(EffectContext context) => context.Source is not null
            && Meets(context.SourceView.Status.Counters.Count(Kind));

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
        {
            if (firing.Source is not Permanent source || firing.SourceObject is not { } subject) return false;
            if (TrackedObject.OnBattlefield(source, subject) is { } live) return Meets(live.Counters.Count(Kind));
            return source.Memory?.Of(subject) is { Zone: Zones.ZoneType.Battlefield } departed
                && Meets(departed.Status.Counters.Count(Kind));
        };
    }

    /// <summary>"It has five or more +1/+1 counters on it" (CR 122.1).</summary>
    public sealed record SelfHasCounters(CounterType Kind, int AtLeast) : SelfCounterThreshold(Kind)
    {
        internal override bool Meets(int count) => count >= AtLeast;

        internal override ObjectFilter AsFilter() => ObjectFilter.HasCounters(Kind, AtLeast);
    }

    /// <summary>"This artifact has fewer than three charge counters on it" (CR 122.1, 603.4).</summary>
    public sealed record SelfHasFewerCounters(CounterType Kind, int Below, string PrintedReference = "it")
        : SelfCounterThreshold(Kind)
    {
        public bool SpellsHasNo { get; init; }

        internal override bool Meets(int count) => count < Below;

        internal override ObjectFilter AsFilter() => !ObjectFilter.HasCounters(Kind, Below);
    }

    /// <summary>"It's attacking alone" (CR 506.5).</summary>
    public sealed record AttackingAlone : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() => new ObjectFilter.IsAttackingAlone();
    }
}
