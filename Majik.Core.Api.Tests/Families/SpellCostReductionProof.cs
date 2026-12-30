using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Exercises every reading in one game. The fixture is a permanent that carries only the line's frame, and each probe is a
/// spell with the characteristics the filter asks for (or lacks exactly one of them), cast by "you" with only the mana its
/// reduced price needs: the spell the filter matches is cast with exactly the reduced price and refused with one mana less
/// (so the amount is exactly the line's, CR 601.2f, 118.7), and a near miss is refused with the reduced price of the
/// matching spell (so it costs its full price). The probes come from the original reading, so a mutant filter that
/// reduces another set of spells, or another amount, gives another outcome.
/// </summary>
public sealed class SpellCostReductionProof : WholeLineProof<SpellCostReductionFamily>
{
    private const string Fixture = "Cost Fixture";
    private const string Original = "original";
    private const string Probes = "probes";
    private const string Outcomes = "outcomes";

    public override string PartitionOf(LineReading node) => SpellCostReductionFamily.PartitionOf(node);

    // CR 607.2d: the reduction of the chosen type is read only on a card that chooses it.
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture,
        TypeLine = "Artifact",
        OracleText = node.Parameters.EndsWith("of the chosen type", StringComparison.Ordinal)
            ? $"As this artifact enters, choose {AsEntersChoiceFamily.CardTypeWords}.\n{Family.TryRender(node)}" : null,
    };

    public override void Arrange(LineReading node, Scene scene) => (scene.Facts[Original], scene.Facts[Probes]) = (node, SpellCostReductionGames.ProbesOf(Frame(node)));

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        // CR 607.2d: the reduction of the chosen type needs the line that chooses it, asked as the source enters.
        var chooses = ((LineReading)scene.Facts[Original]!).Parameters.EndsWith("of the chosen type", StringComparison.Ordinal);
        if (chooses)
            definition.WithAbility(new AsEntersChoiceFamily().Define(new LineReading(AsEntersChoiceFamily.FamilyName,
                $"{AsEntersChoiceFamily.CardTypeWords};this artifact"))!.Value.Single());
        if (!omitLine) definition.WithAbility(Frame(node));
        if (chooses)
        {
            game.Script(scene.You).QueueChoice(_ => [CardType.Instant]);
            game.Enter(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        }
        else game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        var probes = (IReadOnlyList<SpellCostReductionGames.Probe>)scene.Facts[Probes]!;
        var outcomes = new List<bool>();
        foreach (var probe in probes) outcomes.Add(await SpellCostReductionGames.TryCast(game, scene.You, probe));
        scene.Facts[Outcomes] = outcomes;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var probes = (IReadOnlyList<SpellCostReductionGames.Probe>)scene.Facts[Probes]!;
        var outcomes = (IReadOnlyList<bool>)scene.Facts[Outcomes]!;
        outcomes.Should().Equal(probes.Select(p => p.ExpectCast), string.Join("; ", probes.Select(p => p.Label)));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var frame = Frame(node);
        var amount = frame.Generic;
        yield return Reading(frame with { Generic = amount + 1 });
        if (amount > 1) yield return Reading(frame with { Generic = amount - 1 });
        foreach (var filter in SpellCostReductionGames.OtherFilters(frame.Filter!, frame.EachSpell))
            yield return Reading(frame with { Filter = filter });
    }

    internal static CostModifierDef Frame(LineReading node) =>
        (CostModifierDef)new SpellCostReductionFamily().Define(node)!.Value.Single();

    internal static LineReading Reading(CostModifierDef frame) =>
        new(SpellCostReductionFamily.FamilyName,
            $"{frame.Generic};{(frame.EachSpell ? "each " : "")}"
            + (frame.Filter is CostSpellFilter.ChosenType ? "of the chosen type" : CostModifierFamily.Print(frame.Filter!)));
}

/// <summary>The spells the family's games cast, and one cast of each.</summary>
internal static class SpellCostReductionGames
{
    /// <summary>One cast: the spell, the mana its owner has, and whether the cast is expected to be offered and paid.</summary>
    internal sealed record Probe(string Label, Spec Spell, string Funds, bool ExpectCast, int Reduction);

    /// <summary>The characteristics of a spell a probe casts: its card types, subtypes and colours (a colour is a coloured
    /// symbol of its cost, CR 105.2); no colour makes it colourless.</summary>
    internal sealed record Spec(IReadOnlyList<CardType> Types, IReadOnlyList<CardSubtype> Subtypes, IReadOnlyList<ManaColor> Colors,
        int? Power = null)
    {
        public override string ToString() =>
            $"{string.Join(" ", Colors.Select(c => c.ToString().ToLowerInvariant()))} {string.Join(" ", Types)} {string.Join(" ", Subtypes)}"
                .Trim() + (Power is { } power ? $" (power {power})" : "");
    }

    private static readonly ManaColor[] Colours = [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    // What a filter asks of a spell, or forbids of it. Several of them are alternatives of one filter (CR 205.2, 105.2).
    private sealed record Need(
        IReadOnlySet<CardType> Types, IReadOnlySet<CardSubtype> Subtypes, IReadOnlySet<ManaColor> Colors,
        IReadOnlySet<CardType> NoTypes, IReadOnlySet<CardSubtype> NoSubtypes, IReadOnlySet<ManaColor> NoColors,
        bool Colorless, bool Coloured)
    {
        internal static readonly Need None = new(
            new HashSet<CardType>(), new HashSet<CardSubtype>(), new HashSet<ManaColor>(),
            new HashSet<CardType>(), new HashSet<CardSubtype>(), new HashSet<ManaColor>(), false, false);

        // Null when the two cannot both hold of one spell.
        internal Need? With(Need other)
        {
            var merged = new Need(Union(Types, other.Types), Union(Subtypes, other.Subtypes), Union(Colors, other.Colors),
                Union(NoTypes, other.NoTypes), Union(NoSubtypes, other.NoSubtypes), Union(NoColors, other.NoColors),
                Colorless || other.Colorless, Coloured || other.Coloured);
            var clash = merged.Types.Overlaps(merged.NoTypes) || merged.Subtypes.Overlaps(merged.NoSubtypes)
                || merged.Colors.Overlaps(merged.NoColors) || merged.Colorless && (merged.Colors.Count > 0 || merged.Coloured);
            return clash ? null : merged;
        }

        private static HashSet<T> Union<T>(IReadOnlySet<T> a, IReadOnlySet<T> b)
        {
            var set = new HashSet<T>(a);
            set.UnionWith(b);
            return set;
        }
    }

    // The alternatives of a spell the filter matches.
    private static IEnumerable<Need> Matching(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type type => [Need.None with { Types = new HashSet<CardType> { type.Value } }],
        CostSpellFilter.Subtype subtype => [Need.None with { Subtypes = new HashSet<CardSubtype> { subtype.Value } }],
        CostSpellFilter.Color { Value: ManaColor.Colorless } => [Need.None with { Colorless = true }],
        CostSpellFilter.Color color => [Need.None with { Colors = new HashSet<ManaColor> { color.Value } }],
        CostSpellFilter.Except except => Missing(except.Filter),
        CostSpellFilter.Both both => Cross(Matching(both.Left), Matching(both.Right)),
        CostSpellFilter.Either either => Matching(either.Left).Concat(Matching(either.Right)),
        // The games' source names instant as it enters.
        CostSpellFilter.ChosenType => [Need.None with { Types = new HashSet<CardType> { CardType.Instant } }],
        _ => throw new NotSupportedException($"No probe for {filter}."),
    };

    // The alternatives of a spell the filter does not match.
    private static IEnumerable<Need> Missing(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type type => [Need.None with { NoTypes = new HashSet<CardType> { type.Value } }],
        CostSpellFilter.Subtype subtype => [Need.None with { NoSubtypes = new HashSet<CardSubtype> { subtype.Value } }],
        CostSpellFilter.Color { Value: ManaColor.Colorless } => [Need.None with { Coloured = true }],
        CostSpellFilter.Color color => [Need.None with { NoColors = new HashSet<ManaColor> { color.Value } }],
        CostSpellFilter.Except except => Matching(except.Filter),
        CostSpellFilter.Both both => Missing(both.Left).Concat(Missing(both.Right)),
        CostSpellFilter.Either either => Cross(Missing(either.Left), Missing(either.Right)),
        CostSpellFilter.ChosenType => [Need.None with { NoTypes = new HashSet<CardType> { CardType.Instant } }],
        _ => throw new NotSupportedException($"No probe for {filter}."),
    };

    // The spells that fail the filter by one part and meet the rest: a red noncreature for "red creature".
    private static IEnumerable<Need> NearMisses(CostSpellFilter filter) => filter is CostSpellFilter.Both both
        ? Cross(Missing(both.Left), Matching(both.Right)).Concat(Cross(Matching(both.Left), Missing(both.Right)))
        : Missing(filter);

    private static IEnumerable<Need> Cross(IEnumerable<Need> left, IEnumerable<Need> right)
    {
        var rights = right.ToArray();
        foreach (var a in left)
        foreach (var b in rights)
            if (a.With(b) is { } merged) yield return merged;
    }

    /// <summary>The probes of a frame: each spell the filter matches (cast at its reduced price, refused one mana short) and
    /// each near miss (refused at the matching spell's reduced price).</summary>
    internal static IReadOnlyList<Probe> ProbesOf(CostModifierDef frame)
    {
        if (frame.Filter is CostSpellFilter.CreaturePower power) return PowerProbes(frame.Generic, power.Bound.Value);
        var amount = frame.Generic;
        var probes = new List<Probe>();
        var seen = new HashSet<string>();
        var matching = Matching(frame.Filter!).Select(Realize).Where(spec => seen.Add(spec.ToString())).ToList();
        for (var i = 0; i < matching.Count; i++)
        {
            var spec = matching[i];
            probes.Add(new Probe($"{spec} pays the reduced price", spec, Funds(spec, Paid(spec, amount)), true, amount));
            if (i == 0) probes.Add(new Probe($"{spec} is refused one mana short", spec, Funds(spec, Paid(spec, amount) - 1), false, amount));
        }

        // A spell of two colours or two types is each of them (CR 105.2, 205.2).
        if (matching.Count > 0 && DualOf(matching[0], frame.Filter!) is { } dual)
            probes.Add(new Probe($"{dual} pays the reduced price", dual, Funds(dual, Paid(dual, amount)), true, amount));
        foreach (var miss in NearMisses(frame.Filter!).Select(Realize).Where(spec => seen.Add(spec.ToString())))
            probes.Add(new Probe($"{miss} pays full price", miss, Funds(miss, Paid(miss, amount)), false, amount));
        probes.Should().NotBeEmpty();
        return probes;
    }

    private static IReadOnlyList<Probe> PowerProbes(int reduction, int threshold)
    {
        var equal = new Spec([CardType.Creature], [], [ManaColor.Green], threshold);
        var below = equal with { Power = threshold - 1 };
        var vehicle = new Spec([CardType.Artifact], [CardSubtype.Vehicle], [], threshold);
        var probes = new List<Probe>
        {
            new("threshold creature pays the reduced price", equal, "2G", true, reduction),
            new("threshold creature is refused one mana short", equal, "1G", false, reduction),
            new("creature below threshold pays full price", below, "2G", false, reduction),
            new("noncreature Vehicle pays full price", vehicle, "2", false, reduction),
        };
        if (threshold < int.MaxValue)
            probes.Add(new("creature above threshold pays the reduced price",
                equal with { Power = threshold + 1 }, "2G", true, reduction));
        return probes;
    }

    private static Spec? DualOf(Spec spec, CostSpellFilter filter)
    {
        if (filter is CostSpellFilter.Color { Value: not ManaColor.Colorless } && spec.Colors.Count == 1)
            return spec with { Colors = [.. spec.Colors, Colours.First(c => c != spec.Colors[0])] };
        if (filter is CostSpellFilter.Type { Value: CardType.Artifact or CardType.Creature } type)
            return spec with { Types = [CardType.Artifact, CardType.Creature] };
        return null;
    }

    // An Aura spell is a real card, whose price is its own: the generic mana it has left once the line has taken off its amount
    // (an Aura spell is cast with a target, and the engine finds its rules by the card's name).
    private const string AuraSpell = "Bound in Silence";
    private const int AuraGeneric = 2;

    private static bool IsAura(Spec spec) => spec.Subtypes.Contains(CardSubtype.Aura);

    // The generic mana a reduced spell still costs: two beyond the amount, or what is left of the Aura's own.
    private static int Paid(Spec spec, int amount) => IsAura(spec) && AuraGeneric - amount >= 1 ? AuraGeneric - amount
        : IsAura(spec) ? throw new NotSupportedException($"No Aura spell to probe a reduction of {amount}.") : 2;

    // The mana "you" has: the reduced price of a spell whose price is two generic beyond the reduction, or one short of it.
    private static string Funds(Spec spec, int generic) => generic + string.Concat(spec.Colors.Select(Letter));

    private static string Letter(ManaColor color) => color switch
    {
        ManaColor.White => "W", ManaColor.Blue => "U", ManaColor.Black => "B", ManaColor.Red => "R", ManaColor.Green => "G",
        _ => throw new NotSupportedException(color.ToString()),
    };

    private static CardType KindOf(CardSubtype subtype) => subtype switch
    {
        CardSubtype.Arcane => CardType.Instant,
        CardSubtype.Lesson => CardType.Sorcery,
        _ => SubtypeClasses.PermanentType(subtype) ?? throw new NotSupportedException($"No card type for the subtype {subtype}."),
    };

    // The smallest spell that has what the need asks and none of what it forbids.
    private static Spec Realize(Need need)
    {
        var types = need.Types.ToList();
        foreach (var subtype in need.Subtypes)
            if (!types.Contains(KindOf(subtype)))
                types.Add(KindOf(subtype));
        if (types.Count == 0)
            types.Add(new[] { CardType.Creature, CardType.Sorcery, CardType.Artifact, CardType.Enchantment }.First(t => !need.NoTypes.Contains(t)));
        var colors = need.Colors.ToList();
        if (need.Subtypes.Contains(CardSubtype.Aura))
            return need.Colors.Count == 0 && !need.NoColors.Contains(ManaColor.White) && !need.Colorless && need.Types.All(t => t == CardType.Enchantment)
                ? new Spec([CardType.Enchantment], [CardSubtype.Aura], [ManaColor.White])
                : throw new NotSupportedException("The Aura spell the probes cast is white and an enchantment.");
        if (need.Coloured && colors.Count == 0) colors.Add(Colours.First(c => !need.NoColors.Contains(c)));
        return new Spec([.. types.OrderBy(t => t)], [.. need.Subtypes.OrderBy(s => s)], [.. colors.OrderBy(c => c)]);
    }

    /// <summary>The spell: a card of its characteristics whose price is the generic mana beyond the amount the line takes off
    /// (the reduction of <paramref name="reduction"/>) and a coloured symbol for each colour.</summary>
    internal static Card Build(TestGame game, Player owner, Spec spec, int reduction, string name)
    {
        if (IsAura(spec)) return game.Place(owner, AuraSpell, Majik.Core.Zones.ZoneType.Hand);
        var cost = $"{{{reduction + 2}}}" + string.Concat(spec.Colors.Select(c => $"{{{Letter(c)}}}"));
        var primary = spec.Types.Contains(CardType.Creature) ? CardType.Creature : spec.Types[0];
        var builder = primary switch
        {
            CardType.Creature => CardDefinition.Creature(name, cost, spec.Power ?? 1, 1),
            CardType.Artifact => CardDefinition.Artifact(name, cost),
            CardType.Enchantment => CardDefinition.Enchantment(name, cost),
            CardType.Instant => CardDefinition.Instant(name, cost),
            CardType.Sorcery => CardDefinition.Sorcery(name, cost),
            CardType.Planeswalker => CardDefinition.Planeswalker(name, cost, 3),
            _ => throw new NotSupportedException($"No spell of type {primary}."),
        };
        // An instant or a sorcery has a spell ability to cast; the life it gains is no part of the proof.
        if (primary is CardType.Instant or CardType.Sorcery)
            builder.Spell(static _ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        foreach (var type in spec.Types.Where(t => t != primary)) builder.WithType(type);
        if (spec.Subtypes.Count > 0) builder.WithSubtypes([.. spec.Subtypes]);
        var card = DefinitionBuild.Build(builder.Build(), owner);
        if (primary != CardType.Creature && spec.Power is { } power && card is Permanent permanent)
            permanent.SetPrintedPowerToughness(power, 1);
        return (Card)game.Place(owner, card, Majik.Core.Zones.ZoneType.Hand);
    }

    /// <summary>"You" try to cast the probe's spell with only its funds, in a main phase of their own with an empty stack;
    /// what the cast makes of it is the whole outcome. An accepted cast resolves (unless it is left on the stack); a refused
    /// one leaves nothing behind.</summary>
    internal static async Task<bool> TryCast(TestGame game, Player caster, Probe probe, bool resolve = true)
    {
        var spell = Build(game, caster, probe.Spell, probe.Reduction, $"Probe {Guid.NewGuid():N}");
        game.SetTurn(caster);
        game.AddMana(caster, probe.Funds);
        object[] targets = [];
        if (probe.Spell.Subtypes.Contains(CardSubtype.Aura)) targets = [game.Place(caster, "Grizzly Bears")];
        var cast = await game.CastAsync(caster, spell, targets);
        if (cast && resolve) await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        caster.EmptyManaPool();
        return cast;
    }

    /// <summary>The filters that differ from <paramref name="filter"/> by one part: another characteristic, a negation
    /// dropped, one half of a pair; each reads as a line and reduces other spells than the original.</summary>
    internal static IEnumerable<CostSpellFilter> OtherFilters(CostSpellFilter filter, bool eachSpell)
    {
        var colorOnly = eachSpell;
        switch (filter)
        {
            case CostSpellFilter.CreaturePower power:
                yield return new CostSpellFilter.Type(CardType.Creature);
                if (power.Bound.Value > 0)
                    yield return power with { Bound = power.Bound with { Value = power.Bound.Value - 1 } };
                if (power.Bound.Value < int.MaxValue)
                    yield return power with { Bound = power.Bound with { Value = power.Bound.Value + 1 } };
                break;
            case CostSpellFilter.ChosenType:
                yield return new CostSpellFilter.Type(CardType.Creature);
                break;
            case CostSpellFilter.Type type:
                yield return new CostSpellFilter.Type(NextType(type.Value));
                break;
            case CostSpellFilter.Subtype subtype:
                yield return new CostSpellFilter.Subtype(NextSubtype(subtype.Value));
                break;
            case CostSpellFilter.Color color:
                yield return new CostSpellFilter.Color(NextColor(color.Value));
                break;
            case CostSpellFilter.Except except:
                yield return except.Filter;
                foreach (var inner in OtherFilters(except.Filter, colorOnly)) yield return new CostSpellFilter.Except(inner);
                break;
            case CostSpellFilter.Both both:
                yield return both.Left;
                yield return both.Right;
                foreach (var left in OtherFilters(both.Left, colorOnly)) yield return new CostSpellFilter.Both(left, both.Right);
                foreach (var right in OtherFilters(both.Right, colorOnly)) yield return new CostSpellFilter.Both(both.Left, right);
                break;
            case CostSpellFilter.Either either:
                yield return either.Left;
                yield return either.Right;
                foreach (var left in OtherFilters(either.Left, colorOnly)) yield return new CostSpellFilter.Either(left, either.Right, either.UsesAnd);
                foreach (var right in OtherFilters(either.Right, colorOnly)) yield return new CostSpellFilter.Either(either.Left, right, either.UsesAnd);
                break;
        }
    }

    private static readonly CardType[] SpellTypes =
        [CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Sorcery, CardType.Planeswalker];

    private static readonly CardSubtype[] Subtypes = [CardSubtype.Dragon, CardSubtype.Goblin, CardSubtype.Zombie, CardSubtype.Equipment, CardSubtype.Aura];

    private static CardType NextType(CardType type) => SpellTypes[(Array.IndexOf(SpellTypes, type) + 1) % SpellTypes.Length];

    private static CardSubtype NextSubtype(CardSubtype subtype) => Subtypes.First(s => s != subtype);

    private static ManaColor NextColor(ManaColor color) =>
        color == ManaColor.Colorless ? ManaColor.Red : Colours[(Array.IndexOf(Colours, color) + 1) % Colours.Length];
}
