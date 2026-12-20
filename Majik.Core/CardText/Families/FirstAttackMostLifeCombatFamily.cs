using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's first declared attack on the life leader untaps the attacking creatures and adds a combat.</summary>
public sealed class FirstAttackMostLifeCombatFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "first-attack-most-life-combat";
    private const string Wording = "Whenever this creature attacks for the first time each turn, "
        + "if it's attacking the player with the most life or tied for most life, untap all attacking creatures. "
        + "After this phase, there is an additional combat phase.";
    private static readonly LineReading Reading = new(FamilyName, "");
    private static readonly TriggeredAbilityDef Frame = new(
        new TriggerDef.FirstAttacksSelf(),
        new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Untap(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking))),
            new EffectDef.AdditionalCombat())))
    {
        If = new ConditionDef.AttackingMostLifePlayer(),
    };

    public FirstAttackMostLifeCombatFamily() : base(FamilyName, "CR 508.3a", "CR 508.4", "CR 603.4", "CR 701.26b", "CR 500.8") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349159574" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && text == Wording ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Frame.Equals(ability) ? Wording : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (!Frame.Equals(ability)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (Frame.Effect.SourceIn(writer) is not { } effect) return null;
        return new AbilitySourceCall(
            $"WithAbility(new TriggeredAbilityDef(new TriggerDef.FirstAttacksSelf(), {effect})"
            + " { If = new ConditionDef.AttackingMostLifePlayer() })",
            [.. writer.Namespaces]);
    }
}
