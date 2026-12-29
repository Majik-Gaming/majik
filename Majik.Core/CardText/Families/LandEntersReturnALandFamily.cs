using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>The bounce land's line (CR 603.6a, 400.7): "When this land enters, return a land you control to its owner's hand." The parameter is "you control".</summary>
public sealed class LandEntersReturnALandFamily() : WholeLineFamily("land-enters-return-a-land", "CR 603.6a", "CR 400.7"), IAbilitySourceWriter
{
    public const string Line = "When this land enters, return a land you control to its owner's hand.";

    protected override LineReading? ReadLine(string text, CardEntity? card) => text == Line ? new LineReading(Name, "you control") : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "you control" ? Line : null;

    // Rules 603.6a and 608.2d. There is no target. The trigger asks which land to return as it resolves,
    // including the source if its controller controls that land even when it is the only one offered.
    private static readonly TriggeredAbilityDef Frame = new(new TriggerDef.EntersSelf("this land"),
        new EffectDef.ReturnChosenToOwnersHand(new Affected.Each(
            Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl)))
        {
            AskWhenForced = true,
        });

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && reading is { Self: null, Rest: null } ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability == Frame ? Line : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(Frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
