
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 510.1a, 611.3 and 613.11. A static ability selects the
/// characteristic the affected creatures use to assign combat damage.</summary>
public sealed class CombatDamageByToughnessFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "combat-damage-by-toughness";
    private const string Clause = " assigns combat damage equal to its toughness rather than its power.";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);
    private static readonly Selector All = Selector.Permanents(Creature);
    private static readonly Selector Yours = Selector.Permanents(Creature & ObjectFilter.YouControl);

    public CombatDamageByToughnessFamily() : base(FamilyName, "CR 510.1a", "CR 611.3", "CR 613.11")
    {
        Info = Info with { Item = "Majik-Gaming/majik#6374" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.EndsWith(Clause, StringComparison.Ordinal)
            || !LineText.HasOneFace(card) || card.Faces.Count != 0
            || LineText.UnconditionalParagraph(card, text) is not { Face: null }
            || !TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is CardType.Artifact or CardType.Battle
                or CardType.Creature or CardType.Enchantment or CardType.Land or CardType.Planeswalker)) return null;

        var subject = text[..^Clause.Length];
        var grammar = Grammar.Engine.Start(card);
        if (grammar.Read<Affected.Each>(NodeKind.Filter, new Phrase(subject, card)) is not { Distributive: true } group
            || Key(group.Filter) is not { } key) return null;

        var reading = new LineReading(Name, key);
        return PrintLine(reading) == text ? reading : null;
    }

    private static string? Key(Selector selector) => selector == All ? "all" : selector == Yours ? "yours" : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "all" => "Each creature" + Clause,
        "yours" => "Each creature you control" + Clause,
        _ => null,
    };

    private static RuleEffects.StaticCombatRule? Frame(LineReading reading) => reading.Parameters switch
    {
        "all" => RuleEffects.StaticAssignsByToughness(All),
        "yours" => RuleEffects.StaticAssignsByToughness(Yours),
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.StaticCombatRule { Changes.Count: 1 } rule
            || rule.Changes[0] is not RuleChange.AssignsByToughness
            || rule.Affects is not ZoneSelector zone || Key(zone) is null
            || TargetSpecSource.WriteFilter(zone.Filter) is not { } filter) return null;
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticAssignsByToughness(Selector.Permanents({filter})))",
            "Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Targeting");
    }

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains(Clause, StringComparison.Ordinal)) return;

        var family = new CombatDamageByToughnessFamily();
        foreach (var line in LineSplitter.Lines(text))
        {
            if (!LineText.IsUnconditional(line) || family.ReadLine(line.Text, entity) is not { } reading) continue;
            Frame(reading)!.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
