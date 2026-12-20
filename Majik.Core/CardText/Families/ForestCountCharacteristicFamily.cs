using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's ordinary characteristic-defining paragraph setting both stars to its Forest count.</summary>
public sealed class ForestCountCharacteristicFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "forest-count-characteristic";
    private const string Ending = "'s power and toughness are each equal to the number of Forests you control.";
    private static readonly LineReading Reading = new(FamilyName, "Forest", OwnName);
    private static readonly ControlledSubtypePowerToughnessDef Size = new(CardType.Land, CardSubtype.Forest);

    public ForestCountCharacteristicFamily() : base(FamilyName, "CR 109.5", "CR 208.2a", "CR 604.3", "CR 613.4a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348751555" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.EndsWith(Ending, StringComparison.Ordinal)
            || card is not { Layout: "normal", Power: "*", Toughness: "*", Faces.Count: 0 }
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || LineText.UnconditionalParagraph(card, text) is not { Face: null })
            return null;
        return Normalised(text, card) == OwnName + Ending ? Reading : null;
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? OwnName + Ending : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading == Reading ? Seq.Of<AbilityDef>(Size) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Size ? AbilitySourceCall.Needing(
            "WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Land, CardSubtype.Forest))", "Majik.Core.Cards.Types") : null;
}
