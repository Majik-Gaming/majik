using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public sealed partial record CardDefinition
{
    /// <summary>A creature card (see <see cref="CardDefinitionBuilder"/>).</summary>
    public static CardDefinitionBuilder Creature(string name, string manaCost, int power, int toughness) =>
        new(name, manaCost, CardType.Creature, power, toughness, null);

    /// <summary>A creature whose characteristic-defining ability supplies both printed stars (CR 208.2a).</summary>
    public static CardDefinitionBuilder CreatureWithTwoStars(string name, string manaCost) =>
        new(name, manaCost, CardType.Creature, null, null, null, printedPower: "*", printedToughness: "*");

    /// <summary>A creature that prints a star for its power only, which its characteristic-defining ability supplies
    /// (CR 208.2a).</summary>
    public static CardDefinitionBuilder CreatureWithStarPower(string name, string manaCost, int toughness) =>
        new(name, manaCost, CardType.Creature, null, toughness, null,
            printedPower: "*", printedToughness: CardText.DefinitionLiterals.Number(toughness));

    /// <summary>A creature whose printed stats are the card's own words, at least one a star: "2/*", "1+*/1+*" or "*/*+1"
    /// (CR 208.2a). Its characteristic-defining ability supplies each starred number.</summary>
    public static CardDefinitionBuilder CreatureWithStarStats(string name, string manaCost, string power, string toughness)
    {
        static int? Number(string printed) => int.TryParse(printed, out var value) ? value : null;
        if (!power.Contains('*') && !toughness.Contains('*'))
            throw new ArgumentException($"{name}: a starred creature prints a star.", nameof(power));
        return new(name, manaCost, CardType.Creature, Number(power), Number(toughness), null,
            printedPower: power, printedToughness: toughness);
    }

    public static CardDefinitionBuilder Instant(string name, string manaCost) =>
        new(name, manaCost, CardType.Instant, null, null, null);

    public static CardDefinitionBuilder Sorcery(string name, string manaCost) =>
        new(name, manaCost, CardType.Sorcery, null, null, null);

    public static CardDefinitionBuilder Enchantment(string name, string manaCost) =>
        new(name, manaCost, CardType.Enchantment, null, null, null);

    public static CardDefinitionBuilder Artifact(string name, string manaCost) =>
        new(name, manaCost, CardType.Artifact, null, null, null);

    /// <summary>A Vehicle: an artifact that prints a power and toughness (CR 301.7a). The Vehicle subtype is set with
    /// <see cref="CardDefinitionBuilder.WithSubtypes"/>, as every subtype is.</summary>
    public static CardDefinitionBuilder Vehicle(string name, string manaCost, int power, int toughness) =>
        new(name, manaCost, CardType.Artifact, power, toughness, null);

    public static CardDefinitionBuilder Land(string name) =>
        new(name, string.Empty, CardType.Land, null, null, null);

    public static CardDefinitionBuilder Planeswalker(string name, string manaCost, int loyalty) =>
        new(name, manaCost, CardType.Planeswalker, null, null, loyalty);

    /// <summary>An adventurer card (CR 716, 721): the card's own face, and its inset, an Adventure or an Omen with a
    /// spell ability. <paramref name="name"/> is the card data's name, both faces'.</summary>
    public static CardDefinition Adventurer(string name, CardDefinition front, CardDefinition inset)
    {
        ArgumentNullException.ThrowIfNull(front);
        ArgumentNullException.ThrowIfNull(inset);
        if (front.Layout != Layout.Normal || inset.Layout != Layout.Normal || inset.Faces[0].Spell is null)
            throw new ArgumentException($"{name}: each face is a one-face card, and the inset has a spell ability.", nameof(inset));
        return new CardDefinition(name, Layout.Adventure, Seq.Of(front.Faces[0], inset.Faces[0]));
    }

    /// <summary>CR 709.3. An ordinary split card has one spell program for each of its two halves.</summary>
    public static CardDefinition Split(string name, CardDefinition left, CardDefinition right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left is not { Layout: Layout.Normal, Faces: [var first] } || !IsSpellHalf(first)
            || right is not { Layout: Layout.Normal, Faces: [var second] } || !IsSpellHalf(second))
            throw new ArgumentException($"{name}: both halves must define a spell.");
        return new CardDefinition(name, Layout.Split, Seq.Of(first, second));
    }

    internal bool HasSplitSpellFaces => Layout == Layout.Split && Faces is [var left, var right]
        && IsSpellHalf(left) && IsSpellHalf(right);

    // Rule 702.102a. The first face stores the one card-wide keyword.
    internal bool HasFuseKeyword => Faces.Any(static face => face.Abilities.Any(
        static ability => ability is AbilityDef.Keyword { Name: Game.SplitCards.FuseKeyword }));

    // The shared fused target layout has one slot per half. Per-half special costs
    // and modal announcements need their own composition before they can be enabled.
    internal bool HasFusableSpellFaces => HasSplitSpellFaces
        && Faces[0].Abilities is [AbilityDef.Keyword { Name: Game.SplitCards.FuseKeyword, Value: null }]
        && Faces[1].Abilities.Count == 0
        && Faces.All(face => face.Spell is { Targets.Count: <= 1, Kicked: null, Effect: not EffectDef.Modal } spell
            && EffectDef.DividedAmongTargets.In(spell.Effect) is null
            && spell.Targets.All(target => target is { EachOpponent: false, Rules: { DistinctFromRequest: null, ControlledByRequest: null } }));

    private static bool IsSpellHalf(FaceDef face) =>
        face.Spell is not null && face.Printed.Types is [CardType.Instant or CardType.Sorcery];
}

/// <summary>
/// Writes a one-face, normal-layout <see cref="CardDefinition"/> by hand, with the entry
/// points and method names of <see cref="CardData.Definitions.CardDef"/> (its predecessor, which
/// holds closures and so cannot be shared data). It converts implicitly to the definition. The
/// lambdas that configure it are <c>static</c> and never become part of the record.
/// </summary>
public sealed class CardDefinitionBuilder
{
    private readonly string _name;
    private readonly string _manaCost;
    private readonly List<CardType> _types;
    private readonly int? _power;
    private readonly int? _toughness;
    private readonly int? _loyalty;
    private readonly string? _printedPower;
    private readonly string? _printedToughness;
    private readonly List<CardSubtype> _subtypes = [];
    private readonly List<CardSupertype> _supertypes = [];
    private readonly List<ManaColor> _indicator = [];
    private readonly List<AbilityDef> _abilities = [];
    private SpellDef? _spell;

    internal CardDefinitionBuilder(string name, string manaCost, CardType type, int? power, int? toughness, int? loyalty,
        string? printedPower = null, string? printedToughness = null)
    {
        _name = name;
        _manaCost = manaCost;
        _types = [type];
        _power = power;
        _toughness = toughness;
        _loyalty = loyalty;
        _printedPower = printedPower;
        _printedToughness = printedToughness;
    }

    public CardDefinitionBuilder WithSubtype(CardSubtype subtype) { _subtypes.Add(subtype); return this; }

    public CardDefinitionBuilder WithSubtypes(params CardSubtype[] subtypes) { _subtypes.AddRange(subtypes); return this; }

    public CardDefinitionBuilder WithSupertype(CardSupertype supertype) { _supertypes.Add(supertype); return this; }

    public CardDefinitionBuilder WithType(CardType type) { _types.Add(type); return this; }

    public CardDefinitionBuilder WithColorIndicator(ManaColor color) { _indicator.Add(color); return this; }

    /// <summary>A keyword line ("Flying"): the next ability in printed order.</summary>
    public CardDefinitionBuilder WithKeyword(string keyword) => WithAbility(new AbilityDef.Keyword(keyword));

    /// <summary>A keyword with a fixed number ("Bushido 2"): the next ability in printed order.</summary>
    public CardDefinitionBuilder WithKeyword(string keyword, int value) =>
        WithAbility(new AbilityDef.Keyword(keyword) { Value = value });

    /// <summary>The next ability in printed order.</summary>
    public CardDefinitionBuilder WithAbility(AbilityDef ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        _abilities.Add(ability);
        return this;
    }

    /// <summary>"[costs]: [effect]", as an activated ability at any time.</summary>
    public CardDefinitionBuilder Activated(
        Action<CostListBuilder> costs, Action<TargetListBuilder> targets, EffectDef effect) =>
        Activated(costs, targets, effect, TimingDef.AnyTime);

    public CardDefinitionBuilder Activated(
        Action<CostListBuilder> costs, Action<TargetListBuilder> targets, EffectDef effect, TimingDef timing)
    {
        var costList = new CostListBuilder();
        costs(costList);
        var targetList = new TargetListBuilder();
        targets(targetList);
        return WithAbility(new ActivatedAbilityDef(
            new Seq<CostDef>(costList.Parts), new Seq<TargetSpec>(targetList.Specs), effect, timing));
    }

    /// <summary>The spell ability of an instant or a sorcery.</summary>
    public CardDefinitionBuilder Spell(Action<TargetListBuilder> targets, EffectDef effect, SpellDef? kicked = null,
        KickedWording wording = KickedWording.Extra, OptionalPriceKind paidKind = OptionalPriceKind.Kicker)
    {
        var targetList = new TargetListBuilder();
        targets(targetList);
        return WithSpell(new SpellDef(new Seq<TargetSpec>(targetList.Specs), effect, kicked, wording, paidKind));
    }

    /// <summary>The spell ability of an instant or a sorcery, as a record (the definition generator's, which reads it from
    /// a family and has no lambda to hand). A face has one: a second is refused, never written over the first.</summary>
    internal CardDefinitionBuilder WithSpell(SpellDef spell)
    {
        ArgumentNullException.ThrowIfNull(spell);
        if (_spell is not null) throw new InvalidOperationException($"{_name}: the face already has a spell ability.");
        _spell = spell;
        return this;
    }

    /// <summary>A level symbol's inclusive bounds, size and conditional abilities (CR 711.2).</summary>
    public CardDefinitionBuilder WithLevelBand(Effects.PtEffects.Band band,
        Func<CardDefinitionBuilder, CardDefinitionBuilder> abilities)
    {
        ArgumentNullException.ThrowIfNull(abilities);
        var under = abilities(CardDefinition.Creature("level symbol", "", 0, 0)).Build().Faces[0].Abilities;
        return WithAbility(new LevelBandActivation(band, under));
    }

    public CardDefinition Build()
    {
        if (_printedPower is not null && _abilities.Count(ability => ability is FrameDef { DefinesPowerToughness: true }) != 1)
            throw new NotSupportedException($"{_name}: a printed star needs one characteristic-defining ability.");
        return new CardDefinition(_name, Layout.Normal, Seq.Of(new FaceDef(
            new PrintedFace(
                _name, _manaCost, new Seq<CardType>(_types), new Seq<CardSubtype>(_subtypes),
                new Seq<CardSupertype>(_supertypes), _power, _toughness, _loyalty, new Seq<ManaColor>(_indicator),
                PrintedPower: _printedPower, PrintedToughness: _printedToughness),
            new Seq<AbilityDef>(_abilities),
            _spell)));
    }

    public static implicit operator CardDefinition(CardDefinitionBuilder builder) => builder.Build();
}

/// <summary>The cost parts of an activated ability, in the order printed.</summary>
public sealed class CostListBuilder
{
    internal List<CostDef> Parts { get; } = [];

    public CostListBuilder Mana(string cost) => Add(new CostDef.Mana(cost));

    public CostListBuilder Tap() => Add(new CostDef.TapSelf());

    public CostListBuilder SacrificeSelf() => Add(new CostDef.SacrificeSelf());

    public CostListBuilder Sacrifice(ObjectFilter filter, string noun) => Add(new CostDef.Sacrifice(filter, 1, noun));

    public CostListBuilder Discard(int count = 1) => Add(new CostDef.Discard(count));

    private CostListBuilder Add(CostDef part) { Parts.Add(part); return this; }
}

/// <summary>The targets of an ability, as printed.</summary>
public sealed class TargetListBuilder
{
    internal List<TargetSpec> Specs { get; } = [];

    public TargetListBuilder Target(string phrase) => Target(TargetSpec.Target(phrase));

    internal TargetListBuilder Target(TargetSpec spec)
    {
        Specs.Add(spec);
        return this;
    }
}
