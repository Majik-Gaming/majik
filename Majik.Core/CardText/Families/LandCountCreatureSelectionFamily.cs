using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A paid tap ability that looks at six cards, revealing an eligible creature by the current land count
/// before putting it onto the battlefield and bottoming the rest (CR 202.3, 602.2b, 608.2c, 608.2h, 701.20).</summary>
public sealed class LandCountCreatureSelectionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-count-creature-selection";
    private const string Mana = "{4}{G}{G}";
    private const string Text = Mana + ", {T}: Look at the top six cards of your library. You may reveal a creature card "
        + "with mana value less than or equal to the number of lands you control from among them and put it onto "
        + "the battlefield. Put the rest on the bottom in a random order.";
    private static readonly LineReading Reading = new(FamilyName, "4GG;6");
    private static readonly ActivatedAbilityDef Frame = new(
        Seq.Of<CostDef>(new CostDef.Mana(Mana), new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
        new EffectDef.LookAndRevealCreatureForBattlefield(6, new QuantityDef.CountOf(
            new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl)))), TimingDef.AnyTime);

    public LandCountCreatureSelectionFamily() : base(FamilyName, "CR 202.3", "CR 602.2b", "CR 608.2c", "CR 608.2h", "CR 701.20") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738978" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Text && card is { Faces.Count: 0 } && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && LineText.UnconditionalParagraph(card, text) is { Face: null } ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Text : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability == Frame ? Text : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return Frame.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(Mana)}).Tap(), "
                + $"static _ => {{ }}, {effect})", [.. writer.Namespaces])
            : null;
    }
}
