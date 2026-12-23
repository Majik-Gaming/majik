using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Exercises every reading in one game. The fixture is a spell that carries only the line's frame. On one board stand two
/// permanents of the caster the count takes, one it does not, and one of the opponent's that it takes only when the line
/// says "on the battlefield". The spell is refused with one mana less than the printed cost lowered by what the line
/// counts, and cast with exactly that (CR 601.2f, 118.7c): the count is worked out from the original reading, so a mutant
/// that counts another thing, or another amount, is offered or refused at another price.
/// </summary>
public sealed class SelfCostReductionProof : WholeLineProof<SelfCostReductionFamily>
{
    private const string Fixture = "Self Cost Fixture";
    private const string Reduction = "reduction";
    private const string Outcomes = "outcomes";

    /// <summary>The generic mana of the fixture: more than any board here takes off, and a blue symbol beside it.</summary>
    private const int Generic = 12;

    public override string PartitionOf(LineReading node) => SelfCostReductionFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Instant" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var frame = SelfCostGames.Frame(node);
        scene.Facts[Reduction] = SelfCostGames.Expected(frame, SelfCostGames.Board.Standard, seats: 2);
        scene.Facts["frame"] = frame;
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var original = (CostModifierDef)scene.Facts["frame"]!;
        var reduction = (int)scene.Facts[Reduction]!;
        SelfCostGames.SetUp(game, original, SelfCostGames.Board.Standard, scene.You, scene.You);

        var definition = CardDefinition.Instant(Fixture, $"{{{Generic}}}{{U}}");
        if (!omitLine) definition.WithAbility(SelfCostGames.Frame(node));
        definition.Spell(static _ => { }, new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        var spell = (Card)game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);

        var left = Math.Max(0, Generic - reduction);
        scene.Facts[Outcomes] = new[]
        {
            await SelfCostGames.TryCast(game, scene.You, spell, $"{left - 1}U"),
            await SelfCostGames.TryCast(game, scene.You, spell, $"{left}U"),
        };
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ((bool[])scene.Facts[Outcomes]!).Should().Equal([false, true], $"the spell costs {scene.Facts[Reduction]} less");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var words = node.Parameters.Split(';');
        LineReading With(params string[] parts) => new(SelfCostReductionFamily.FamilyName, string.Join(";", parts));
        switch (words[0])
        {
            case SelfCostReductionFamily.UndauntedPartition:
                yield return With(SelfCostReductionFamily.AffinityPartition, "artifact");
                break;
            case SelfCostReductionFamily.AffinityPartition:
                yield return With(words[0], OtherNoun(words[1]));
                yield return With(SelfCostReductionFamily.UndauntedPartition);
                break;
            case SelfCostReductionFamily.PerPermanentPartition:
                yield return With([words[0], Next(words[1]), .. words[2..]]);
                yield return With([words[0], words[1], OtherNoun(words[2]), .. words[3..]]);
                yield return With([words[0], words[1], words[2], words[3] == "you" ? "all" : "you"]);
                if (words.Length == 5) yield return With([.. words[..4], Next(words[4])]);
                break;
            case SelfCostReductionFamily.TotalPartition:
                yield return With(words[0], words[1] == "power" ? "mana value" : "power", words[2]);
                yield return With(words[0], words[1], OtherNoun(words[2]));
                break;
        }

        static string Next(string number) => $"{int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) + 1}";
        static string OtherNoun(string noun) => noun == "Island" ? "Swamp" : "Island";
    }
}

/// <summary>The boards the family's games count, the number each reading takes off on them, and one cast.</summary>
internal static class SelfCostGames
{
    internal static CostModifierDef Frame(LineReading reading) =>
        (CostModifierDef)new SelfCostReductionFamily().Define(reading)!.Value.Single();

    /// <summary>How many of the counted permanents each side has, and how many the count does not take.</summary>
    internal sealed record Board(int Yours, int Theirs, int Others)
    {
        internal static readonly Board Standard = new(2, 1, 1);
    }

    // The i-th counted permanent has its own power and mana value, so a sum of one is never a sum of the other. A line
    // that asks for a power counts only permanents that have it.
    private static int PowerOf(int i, int? minimum) => Math.Max(2, minimum ?? 0) + i;
    private static int ManaValueOf(int i) => 1 + i;

    /// <summary>What the frame takes off on <paramref name="board"/>, worked out from the frame's own words.</summary>
    internal static int Expected(CostModifierDef frame, Board board, int seats)
    {
        var amount = (CostZoneAmount)frame.Amount!;
        if (amount.Scope == CostZoneScope.Opponents && amount.Filter is null) return frame.Generic * (seats - 1);
        var value = Enumerable.Range(0, board.Yours).Concat(Enumerable.Range(0, amount.Scope == CostZoneScope.All ? board.Theirs : 0))
            .Sum(i => amount.Measure switch
            {
                CostZoneMeasure.Power => PowerOf(i, amount.MinimumPower),
                CostZoneMeasure.ManaValue => ManaValueOf(i),
                _ => 1,
            });
        return frame.Generic * value;
    }

    /// <summary>Puts the board's permanents on the battlefield: yours as <paramref name="owner"/>'s cards that
    /// <paramref name="you"/> control (CR 108.3, 109.5), or token copies of them (CR 707.2), theirs on every other side,
    /// and some the count does not take.</summary>
    internal static List<Permanent> SetUp(TestGame game, CostModifierDef frame, Board board, Player you, Player owner,
        Func<Permanent, Permanent>? take = null)
    {
        var amount = (CostZoneAmount)frame.Amount!;
        var mine = new List<Permanent>();
        if (amount.Filter is null) return mine;
        for (var i = 0; i < board.Yours; i++)
        {
            var placed = Put(game, owner, Counted(amount, i));
            var held = take is null ? placed : take(placed);
            if (!held.IsTapped) held.Tap();
            mine.Add(held);
        }

        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)).Take(1))
            for (var i = 0; i < board.Theirs; i++)
                Put(game, other, Counted(amount, i));
        for (var i = 0; i < board.Others; i++)
            Put(game, you, Uncounted(amount.Filter, you));
        // A near miss of a power bound: the same kind of permanent, one short of it.
        if (amount.MinimumPower is { } minimum)
            Put(game, you, Matching($"Short {Guid.NewGuid():N}", amount.Filter, minimum - 1, 1));
        return mine;
    }

    private static Permanent Put(TestGame game, Player player, CardDefinition definition)
    {
        var card = (Permanent)game.Place(player, DefinitionBuild.Build(definition, player));
        // CR 601.2g: a tapped permanent counts and pays for nothing, so only the funds a test gives pay.
        if (!card.IsTapped) card.Tap();
        card.ClearSummoningSickness();
        return card;
    }

    /// <summary>The <paramref name="index"/>-th permanent of <paramref name="amount"/>'s filter.</summary>
    internal static CardDefinition Counted(CostZoneAmount amount, int index) =>
        Matching($"Counted {index} {Guid.NewGuid():N}", amount.Filter!, PowerOf(index, amount.MinimumPower), ManaValueOf(index));

    private static CardDefinition Uncounted(CostSpellFilter filter, Player probe)
    {
        // The first kind of permanent the filter does not take.
        foreach (var other in new CostSpellFilter[]
        {
            new CostSpellFilter.Type(CardType.Creature), new CostSpellFilter.Type(CardType.Enchantment),
            new CostSpellFilter.Type(CardType.Artifact), new CostSpellFilter.Type(CardType.Land),
        })
        {
            var definition = Matching($"Uncounted {Guid.NewGuid():N}", other, 1, 1);
            IReadOnlySet<Majik.Core.ValueObjects.ManaColor>? colors = null;
            if (!filter.Matches(DefinitionBuild.Build(definition, probe), ref colors)) return definition;
        }

        throw new NotSupportedException($"No permanent the filter {filter} does not take.");
    }

    private static CardDefinition Matching(string name, CostSpellFilter filter, int power, int manaValue)
    {
        var types = new List<CardType>();
        var subtypes = new List<CardSubtype>();
        Read(filter);
        void Read(CostSpellFilter part)
        {
            switch (part)
            {
                case CostSpellFilter.Type type: types.Add(type.Value); break;
                case CostSpellFilter.Subtype subtype: subtypes.Add(subtype.Value); break;
                case CostSpellFilter.Both both: Read(both.Left); Read(both.Right); break;
                case CostSpellFilter.Except: break;
                default: throw new NotSupportedException($"No permanent for {part}.");
            }
        }

        if (types.Count == 0)
            types.Add(subtypes switch
            {
                [CardSubtype.Equipment] => CardType.Artifact,
                [CardSubtype.Forest or CardSubtype.Island or CardSubtype.Swamp or CardSubtype.Mountain or CardSubtype.Plains
                    or CardSubtype.Gate or CardSubtype.Town] => CardType.Land,
                _ => CardType.Creature,
            });
        var cost = $"{{{manaValue}}}";
        var primary = types.Contains(CardType.Creature) ? CardType.Creature : types[0];
        var builder = primary switch
        {
            CardType.Creature => CardDefinition.Creature(name, cost, power, 3),
            CardType.Artifact => CardDefinition.Artifact(name, cost),
            CardType.Enchantment => CardDefinition.Enchantment(name, cost),
            CardType.Land => CardDefinition.Land(name),
            CardType.Planeswalker => CardDefinition.Planeswalker(name, cost, 3),
            _ => throw new NotSupportedException($"No permanent of type {primary}."),
        };
        foreach (var type in types.Where(t => t != primary)) builder.WithType(type);
        if (subtypes.Count > 0) builder.WithSubtypes([.. subtypes]);
        return builder.Build();
    }

    /// <summary>"You" try to cast <paramref name="spell"/> with only <paramref name="funds"/>; what the cast makes of it is the
    /// whole outcome. An accepted cast stays on the stack; a refused one leaves nothing behind.</summary>
    internal static async Task<bool> TryCast(TestGame game, Player caster, Card spell, string funds, params object[] targets)
    {
        game.AddMana(caster, funds);
        // One prompt for one target clause, however many it takes.
        if (targets.Length > 0) game.Script(caster).QueueTargets(targets);
        var cast = await game.CastAsync(caster, spell);
        using var scope = game.Game.EnterScope();
        caster.EmptyManaPool();
        return cast;
    }
}
