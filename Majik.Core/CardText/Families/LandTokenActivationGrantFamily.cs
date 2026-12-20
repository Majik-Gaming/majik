using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent gives its controller's lands a tap ability that creates Treasure.</summary>
public sealed class LandTokenActivationGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-token-activation-grant";
    private const string Treasure = "treasure";
    private const string Quoted = "{T}: Create a Treasure token.";
    private const string Line = "Lands you control have \"" + Quoted + "\"";
    private static readonly string[] PermanentTypes = ["Artifact", "Battle", "Creature", "Enchantment", "Land", "Planeswalker"];
    private static readonly StaticActivatedAbilityGrant Frame = new(
        ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl,
        new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure), TimingDef.AnyTime),
        Quoted);

    public LandTokenActivationGrantFamily() : base(FamilyName, "CR 113.7a", "CR 602.2", "CR 605.1a", "CR 611.3a", "CR 613.1f", "CR 111.10a")
        => Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349125660" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Line && card is not null && LineText.HasOneFace(card) && PermanentTypes.Any(type => LineText.IsA(card, type))
            ? new LineReading(Name, Treasure) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Treasure, Self: null, Rest: null } ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability == Frame ? Line : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(Frame.Recipients) is not { } filter || Frame.Activation.Effect.SourceIn(writer) is not { } effect)
            return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new StaticActivatedAbilityGrant({filter},\n"
            + $"            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,\n"
            + $"                {effect}, TimingDef.AnyTime),\n"
            + $"            {DefinitionLiterals.Literal(Quoted)}))", [.. writer.Namespaces]);
    }
}
