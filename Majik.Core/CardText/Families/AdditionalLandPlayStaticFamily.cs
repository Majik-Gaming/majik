using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's ordinary static paragraph grants its controller one more land play on each of their turns (CR 305.2a).</summary>
public sealed class AdditionalLandPlayStaticFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "additional-land-play-each-turn";
    private const string Permission = "You may play an additional land on each of your turns.";
    private static readonly LineReading Reading = new(FamilyName, "1");
    private static readonly string[] PermanentTypes = ["Artifact", "Battle", "Creature", "Enchantment", "Land", "Planeswalker"];

    public AdditionalLandPlayStaticFamily() : base(FamilyName, "CR 305.2a", "CR 305.3", "CR 611.3a", "CR 613.1f") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738978" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Permission && card is { Faces.Count: 0 } && LineText.HasOneFace(card)
        && PermanentTypes.Any(type => LineText.IsA(card, type))
        && LineText.UnconditionalParagraph(card, text) is { Face: null } ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Permission : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new StaticAdditionalLandPlayDef()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticAdditionalLandPlayDef ? new AbilitySourceCall("WithAbility(new StaticAdditionalLandPlayDef())") : null;
}
