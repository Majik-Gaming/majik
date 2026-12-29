using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The active player may pay to untap the exact creature named when their upkeep began (CR 118.12, 400.7, 503.1).</summary>
public sealed class EnchantedUpkeepUntapFamily : WholeLineFamily, IAbilitySourceWriter
{
    public EnchantedUpkeepUntapFamily() : base(FamilyName, "CR 118.12", "CR 400.7", "CR 503.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360756499" };
    public const string FamilyName = "enchanted-upkeep-untap";
    private const string Head = "At the beginning of the upkeep of enchanted creature's controller, that player may ";
    private const string Tail = ". If the player does, untap that creature.";
    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Tail];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !StaticRuleSubject.HasAttachmentType(card, "Enchanted creature")
            || !text.StartsWith(Head + "pay ", StringComparison.Ordinal) || !text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var cost = text[(Head.Length + 4)..^Tail.Length];
        return Price(cost) is not null ? new(Name, cost) : null;
    }

    private static CostDef.Mana? Price(string words) =>
        ResolutionCostWords.Read("pay " + words, new Phrase(words), Grammar.Engine.Start()) as CostDef.Mana;

    protected override string? PrintLine(LineReading reading) => reading is { Self: null, Rest: null }
        && Price(reading.Parameters) is { } cost ? Head + "pay " + cost.Cost + Tail : null;

    internal static TriggeredAbilityDef Frame(CostDef.Mana cost) => new(new TriggerDef.EnchantedCreatureControllersUpkeep(),
        new EffectDef.MayPay(cost, new EffectDef.Untap(new Affected.TriggeringPermanent()),
            who: new Affected.TriggeringPlayer()));

    public override Seq<AbilityDef>? Define(LineReading reading) => reading is { Self: null, Rest: null }
        && Price(reading.Parameters) is { } cost ? Seq.Of<AbilityDef>(Frame(cost)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        CostOf(ability) is { } cost ? AbilitySourceCall.Needing(
            $"WithAbility(EnchantedUpkeepUntapFamily.Frame(new CostDef.Mana({DefinitionLiterals.Literal(cost)})))",
            "Majik.Core.CardText.Families") : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        CostOf(ability) is { } cost ? Head + "pay " + cost + Tail : null;

    private static string? CostOf(AbilityDef ability) => ability is TriggeredAbilityDef
        { When: TriggerDef.EnchantedCreatureControllersUpkeep, Effect: EffectDef.MayPay { Price: CostDef.Mana price } }
        && ActivationCostRows.IsFixedMana(price) && ability == Frame(price) ? price.Cost : null;
}
