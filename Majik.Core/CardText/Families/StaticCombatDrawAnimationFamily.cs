using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The turn-limited artifact and enchantment animation with a quoted combat-damage trigger.</summary>
public sealed class StaticCombatDrawAnimationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-combat-draw-animation";
    private const string Parameters = "artifact-or-enchantment";
    private const string Line = "During your turn, each non-Equipment artifact and non-Aura enchantment you control with mana value 4 or greater "
        + "is a 4/4 Elemental creature in addition to its other types and has indestructible, haste, and "
        + "\"Whenever this creature deals combat damage to a player, draw a card.\"";

    public StaticCombatDrawAnimationFamily() : base(FamilyName, "CR 109.5", "CR 202.3", "CR 205.1b", "CR 603.2", "CR 611.3a", "CR 613.6") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348363827" };

    private static ObjectFilter Recipients { get; } = ObjectFilter.DuringYourTurn & ObjectFilter.YouControl
        & ObjectFilter.PermanentManaValueAtLeast(4)
        & ((ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardSubtype.Equipment))
            | (ObjectFilter.Is(CardType.Enchantment) & !ObjectFilter.Is(CardSubtype.Aura)));

    private static TriggeredAbilityDef CombatDraw { get; } = new(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, "this creature"),
        new EffectDef.Draw(new QuantityDef.Fixed(1)));

    private static AbilityDef.Static Animation { get; } = new(ContinuousEffectDef.Of(Selector.Permanents(Recipients),
        new LayerPart.Type(TypeChange.Add(types: [CardType.Creature], subtypes: [CardSubtype.Elemental])),
        new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Keyword("Indestructible"), new AbilityDef.Keyword("Haste"), CombatDraw)),
        new LayerPart.PtSet(PtFormula.Of(4, 4))));

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.Bare(text) == Line
        && LineText.UnconditionalParagraph(card, Line) is { Face: null }
            ? new(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is not null
        ? Seq.Of<AbilityDef>(Animation) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Animation) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(Recipients) is not { } filter || TriggeredLineFamily.SourceOf(CombatDraw, writer) is not { } trigger)
            return null;
        return AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),\n"
            + "            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature], subtypes: [CardSubtype.Elemental])),\n"
            + "            new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Keyword(\"Indestructible\"), new AbilityDef.Keyword(\"Haste\"),\n"
            + $"            {trigger})),\n"
            + "            new LayerPart.PtSet(PtFormula.Of(4, 4)))))", ["Majik.Core.Layers", .. writer.Namespaces]);
    }
}
