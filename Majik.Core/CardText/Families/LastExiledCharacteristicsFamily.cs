using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "As long as a card exiled with this creature is a creature card, this creature has the power, toughness, and creature
/// types of the last creature card exiled with it. It's still a &lt;type&gt;." (CR 607.2a, 613.1d, 613.4b): the values are
/// those of that card in exile (CR 604.3), the types replace its creature types and the named one stays. One effect, first
/// in layer 4, where its condition is asked (CR 613.6). The card is recorded by a linked exile of the same face
/// (<see cref="ExileLinkage"/>). "The exiled card", a counted "as long as", keywords or other values are other lines.
/// The parameter is the type it keeps.
/// </summary>
public sealed partial class LastExiledCharacteristicsFamily : WholeLineFamily, IAbilitySourceWriter, IReadsExiled
{
    public LastExiledCharacteristicsFamily()
        : base("last-exiled-characteristics", "CR 607.2a", "CR 613.1d", "CR 613.4b", "CR 613.6") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985987" };

    private const string Lead = "As long as a card exiled with this creature is a creature card, this creature has the power, "
        + "toughness, and creature types of the last creature card exiled with it. It's still a ";

    [GeneratedRegex(@"^(?<type>[A-Z][a-z]+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Kept();

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var line = LineText.Bare(text);
        return line.StartsWith(Lead, StringComparison.Ordinal) && Kept().Match(line[Lead.Length..]) is { Success: true } kept
            && CreatureTypes.ToSubtype(kept.Groups["type"].Value) is not null
            ? new LineReading(Name, kept.Groups["type"].Value) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && CreatureTypes.ToSubtype(reading.Parameters) is not null
            ? Lead + reading.Parameters + "." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null || CreatureTypes.ToSubtype(reading.Parameters) is not { } keeps
            ? null : Seq.Of<AbilityDef>(Ability(keeps));

    private static readonly ObjectFilter CreatureCard = ObjectFilter.Is(CardType.Creature);

    private static AbilityDef.Static Ability(CardSubtype keeps) => new(ContinuousEffectDef.Of(
        Selector.SourceMatching(new ObjectFilter.ExiledWithIt(CreatureCard)),
        new LayerPart.Type(TypeChange.CreatureTypesOfLastExiled(CreatureCard, keeps)),
        new LayerPart.PtSet(new PtFormula(new Quantity.OfLastExiled(CreatureCard, false),
            new Quantity.OfLastExiled(CreatureCard, true)))));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null, Effect: var effect })
            return null;
        foreach (var keeps in Enum.GetValues<CardSubtype>())
        {
            var made = Ability(keeps);
            if (made.Effect.Affects == effect.Affects && made.Effect.Parts.SequenceEqual(effect.Parts)
                && made.Effect.Duration == effect.Duration)
                return AbilitySourceCall.Needing(Written(keeps),
                    ["Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting"]);
        }

        return null;
    }

    private static string Written(CardSubtype keeps) =>
        $$"""
        WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                    Selector.SourceMatching(new ObjectFilter.ExiledWithIt(ObjectFilter.Is(CardType.Creature))),
                    new LayerPart.Type(TypeChange.CreatureTypesOfLastExiled(ObjectFilter.Is(CardType.Creature), CardSubtype.{{keeps}})),
                    new LayerPart.PtSet(new PtFormula(new Quantity.OfLastExiled(ObjectFilter.Is(CardType.Creature), false),
                        new Quantity.OfLastExiled(ObjectFilter.Is(CardType.Creature), true))))))
        """;
}
