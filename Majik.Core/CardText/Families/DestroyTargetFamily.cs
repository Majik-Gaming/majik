using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

/// <summary>
/// "Destroy target [permanent types]." as an ordinary paragraph of a single-face instant or sorcery (CR 115.1a, 701.8). The parameters are
/// the card types a permanent of the line may have, in printed order, joined by " or ": "artifact or enchantment".
/// "permanent" and "nonland permanent" are all the types of CR 110.4, and all but land. The paid-sacrifice
/// reading is "{1}, Sacrifice this creature: Destroy target artifact or enchantment." (CR 602.2b). Other paragraphs need their own proofs.
/// </summary>
public sealed class DestroyTargetFamily : WholeLineFamily, IAbilitySourceWriter, ISpellParagraph
{
    internal override bool ReadsFuseSpellPair => true;

    public const string SpellPartition = "spell";
    public const string SacrificePartition = "paid-sacrifice";
    private static readonly string[] Types = ["artifact", "battle", "creature", "enchantment", "land", "planeswalker"];
    private static readonly string Permanent = string.Join(" or ", Types);
    private static readonly string Nonland = string.Join(" or ", Types.Where(t => t != "land"));
    private const string Listed = "listed ";
    private const string ArtifactOrEnchantment = "artifact or enchantment";
    private const string PaidSacrifice = SacrificePartition + ";" + ArtifactOrEnchantment;
    private const string Mana = "{1}";
    private const string ActivationPrefix = Mana + ", Sacrifice this creature: ";
    private const string ActivatedLine = ActivationPrefix + "Destroy target " + ArtifactOrEnchantment + ".";
    private static readonly ActivatedAbilityDef PaidSacrificeAbility =
        new(Seq.Of<CostDef>(new CostDef.Mana(Mana), CostDef.SacrificeSelf.ThisCreature),
            Seq.Of(OfTypes(CardType.Artifact, CardType.Enchantment)), Destruction(), TimingDef.AnyTime);

    public DestroyTargetFamily() : base("destroy-target", "CR 701.8", "CR 115.1a", "CR 110.4", "CR 602.2b", "CR 608.2b") =>
        Info = Info with { Form = ProofForm.Scenarios, Partitions = [SpellPartition, SacrificePartition] };

    public static string PartitionOf(LineReading reading) => reading.Parameters == PaidSacrifice ? SacrificePartition : SpellPartition;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Text != ActivatedLine && !printed.Text.StartsWith("Destroy target ", StringComparison.Ordinal))
            return null;
        var face = printed.Face;
        if (face is not null)
        {
            if (!SplitCards.IsFuseSpellPair(card) || card.Faces.SingleOrDefault(f => f.Name == face) is not { } half)
                return null;
            card = LineText.IndividualFace(half);
        }
        if (card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        text = LineText.Bare(printed.Text);
        if (text == ActivatedLine && LineText.IsA(card, "Creature"))
            return new(Name, PaidSacrifice);
        if (!LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")) return null;
        var m = Regex.Match(text, @"^Destroy target ([a-z, ]+)\.$", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        var phrase = m.Groups[1].Value;
        if (phrase == "permanent") return new(Name, Permanent, Rest: face);
        if (phrase == "nonland permanent") return new(Name, Nonland, Rest: face);
        var parts = phrase.Replace(", or ", ", ", StringComparison.Ordinal).Replace(" or ", ", ", StringComparison.Ordinal).Split(", ");
        if (!Valid(parts) || PhraseOf(parts) != phrase) return null;
        // Preserve existing citations. An explicit list can name every nonland type and still take an artifact land.
        var list = string.Join(" or ", parts);
        return new(Name, list == Permanent || list == Nonland ? Listed + list : list, Rest: face);
    }

    private static bool Valid(IReadOnlyList<string> kinds) =>
        kinds.All(Types.Contains) && kinds.Distinct().Count() == kinds.Count;

    private static string[]? ExplicitTypes(string parameters)
    {
        if (parameters == Listed + Permanent || parameters == Listed + Nonland) parameters = parameters[Listed.Length..];
        var kinds = parameters.Split(" or ");
        return Valid(kinds) ? kinds : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (IsPaidSacrifice(reading)) return ActivatedLine;
        var clause = reading.Parameters == Permanent ? "Destroy target permanent."
            : reading.Parameters == Nonland ? "Destroy target nonland permanent."
            : ExplicitTypes(reading.Parameters) is { } kinds ? $"Destroy target {PhraseOf(kinds)}." : null;
        return clause is not null && reading.Rest is { } face ? $"{face}: {clause}" : clause;
    }

    private static string PhraseOf(IReadOnlyList<string> kinds) =>
        kinds.Count == 1 ? kinds[0]
        : kinds.Count == 2 ? $"{kinds[0]} or {kinds[1]}"
        : string.Join(", ", kinds.Take(kinds.Count - 1)) + ", or " + kinds[^1];

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && reading.Self is null
        && TargetOf(reading.Parameters) is { } target
            ? SpellFor(target)
            : null;

    EffectDef? ISpellParagraph.ReadIn(LineReading reading, CardEntity face, IGrammar session) =>
        DefineSpell(reading) is { Targets: [var target] }
            ? new EffectDef.Destroy(new Affected.Target(session.DeclareTarget(target))) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        IsPaidSacrifice(reading) ? Seq.Of<AbilityDef>(PaidSacrificeAbility) : null;

    private bool IsPaidSacrifice(LineReading reading) =>
        reading is { Self: null, Rest: null, Parameters: PaidSacrifice } && reading.Family == Name;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || frame != PaidSacrificeAbility) return null;
        var target = SourceOf(frame.Targets[0])!;
        return AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(\"{Mana}\"), "
            + $"CostDef.SacrificeSelf.ThisCreature),\n            Seq.Of({target}), "
            + "new EffectDef.Destroy(new Affected.Target(0)), TimingDef.AnyTime))", NamespacesOf(target));
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && frame == PaidSacrificeAbility ? ActivatedLine : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell is { Effect: EffectDef.Destroy, Targets: [var target] } && spell == SpellFor(target)
        && SourceOf(target) is { } source
            ? AbilitySourceCall.Needing($"Spell(static targets => targets.Target({source}),\n"
                + "            new EffectDef.Destroy(new Affected.Target(0)))", NamespacesOf(source))
            : null;

    private static EffectDef.Destroy Destruction() => new(new Affected.Target(0));

    private static SpellDef SpellFor(TargetSpec target) => new(Seq.Of(target), Destruction());

    private static TargetSpec? TargetOf(string parameters)
    {
        if (parameters == Permanent) return TargetSpec.Permanent();
        if (parameters == Nonland) return TargetSpec.NonlandPermanent();
        if (parameters == "creature") return TargetSpec.CreaturePermanent;
        return ExplicitTypes(parameters) is { } kinds
            ? OfTypes([.. kinds.Select(kind => Enum.Parse<CardType>(kind, ignoreCase: true))])
            : null;
    }

    /// <summary>One permanent of any of <paramref name="types"/>, with the label those types print. A generated definition
    /// names the types only and carries no printed words.</summary>
    internal static TargetSpec OfTypes(params CardType[] types) =>
        new(Selector.Permanents(types.Select(ObjectFilter.Is).Aggregate((left, right) => left | right)), 1, 1, new())
        {
            Description = "target " + PhraseOf([.. types.Select(type => type.ToString().ToLowerInvariant())]),
        };

    // Only the target specs TargetOf makes, so a spec with other terms, counts or rules is written by no one.
    private static string? SourceOf(TargetSpec target)
    {
        if (target == TargetSpec.Permanent()) return "TargetSpec.Permanent()";
        if (target == TargetSpec.NonlandPermanent()) return "TargetSpec.NonlandPermanent()";
        if (target == TargetSpec.CreaturePermanent) return "TargetSpec.CreaturePermanent";
        return target.Filter is ZoneSelector { Zone: ZoneType.Battlefield } selector
            && TypesOf(selector.Filter) is { } types && types.Distinct().Count() == types.Count && OfTypes([.. types]) == target
            ? $"DestroyTargetFamily.OfTypes({string.Join(", ", types.Select(type => $"CardType.{type}"))})"
            : null;
    }

    private static List<CardType>? TypesOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } when Types.Contains(type.ToString().ToLowerInvariant()) => [type],
        ObjectFilter.Or(var left, var right) when TypesOf(left) is { } a && TypesOf(right) is { } b => [.. a, .. b],
        _ => null,
    };

    private static string[] NamespacesOf(string source) =>
        source.Contains("CardType.", StringComparison.Ordinal)
            ? ["Majik.Core.CardText", "Majik.Core.Cards.Types"]
            : ["Majik.Core.Targeting"];
}
