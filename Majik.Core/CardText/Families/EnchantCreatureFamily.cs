using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 303.4, 702.5 and 704.5m. The exact creature enchant ability of an ordinary Aura.</summary>
public sealed class EnchantCreatureFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "enchant-creature";
    internal const string Keyword = "Enchant creature";

    public EnchantCreatureFamily() : base(FamilyName, "CR 303.4", "CR 702.5", "CR 704.5m") =>
        Info = Info with { Item = "Majik-Gaming/majik#4895" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (LineText.Bare(text) != Keyword || card is null || card.Layout is not ("normal" or null)
            || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        var types = TypeLineParser.Parse(card.TypeLine);
        return types.Types.Contains(CardType.Enchantment) && types.Subtypes.Contains(CardSubtype.Aura)
            && LineText.UnconditionalParagraph(card, Keyword) is { Face: null }
                ? new LineReading(Name, "creature") : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "creature", Self: null, Rest: null } ? Keyword : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new EnchantCreatureDef()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is EnchantCreatureDef
            ? AbilitySourceCall.Needing("WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())", "Majik.Core.CardText.Families")
            : null;

    internal sealed record EnchantCreatureDef : FrameDef
    {
        internal override void Materialize(FrameBuildContext context) =>
            context.AddMarker(new KeywordAbility(EnchantCreatureFamily.Keyword, context.Card, context.Card.Owner));
    }
}
