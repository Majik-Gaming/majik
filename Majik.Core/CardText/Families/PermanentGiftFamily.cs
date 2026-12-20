using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.174. A creature permanent's card Gift keyword and a separate effect conditional on its promise.</summary>
public sealed class PermanentGiftFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "permanent-gift";
    public const string CardGift = "card";
    public const string Destroy = "destroy-artifact-or-enchantment";
    private const string Head = "When ";
    private const string Target = "target artifact or enchantment an opponent controls";
    private const string DestroyTail = " enters, if the gift was promised, destroy " + Target + ".";
    private static readonly TargetSpec OpponentsArtifactOrEnchantment = new(
        Selector.Permanents((ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Enchantment)) & ObjectFilter.AnOpponentControls),
        1, 1, TargetRules.None) { Description = Target };

    public PermanentGiftFamily() : base(FamilyName, "CR 702.174", "CR 400.7d", "CR 603.3d", "CR 603.4", "CR 707.10",
        "CR 608.2b", "CR 608.2h", "CR 701.8a", "CR 102.2", "CR 102.4") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349002963",
            Form = ProofForm.Scenarios,
            Partitions = [CardGift, Destroy],
            Wordings = ["an opponent"],
        };

    public static string PartitionOf(LineReading reading) => reading.Parameters;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = LineText.Bare(text);
        var gift = bare == PermanentCardGiftDef.GiftKeyword;
        if (!gift && (bare.Length <= Head.Length + DestroyTail.Length
            || !bare.StartsWith(Head, StringComparison.Ordinal) || !bare.EndsWith(DestroyTail, StringComparison.Ordinal)))
            return null;
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature"))
            return null;

        // This slice supports one additional Gift cost. The intervening condition must refer to that printed ability.
        if (PrintedLines.Of(card).Count(line => LineText.IsUnconditional(line)
                && LineText.Bare(line.RecordText) == PermanentCardGiftDef.GiftKeyword) != 1)
            return null;
        if (gift) return new(Name, CardGift);
        var self = bare[Head.Length..^DestroyTail.Length];
        return self != OwnName && SelfReference.IsWholeReference(self, card) ? new(Name, Destroy, Self: self) : null;
    }

    protected override string? PrintLine(LineReading reading) => reading switch
    {
        { Parameters: CardGift, Self: null, Rest: null } => PermanentCardGiftDef.GiftKeyword,
        { Parameters: Destroy, Self.Length: > 0, Rest: null } => Head + reading.Self + DestroyTail,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is null ? null
        : reading.Parameters == CardGift ? Seq.Of<AbilityDef>(new PermanentCardGiftDef())
        : Seq.Of<AbilityDef>(Destruction(new TriggerDef.EntersSelf(reading.Self)));

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        citation == Cite(new(Name, Destroy)) ? new(Name, Destroy, Self: "this creature") : base.UnciteCore(citation, card);

    internal static TriggeredAbilityDef Destruction(TriggerDef.EntersSelf when) =>
        new(when, new EffectDef.Destroy(new Affected.Target(0)), Seq.Of(OpponentsArtifactOrEnchantment))
        {
            If = new ConditionDef.GiftWasPromised(),
        };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is PermanentCardGiftDef)
            return AbilitySourceCall.Needing("WithAbility(new PermanentCardGiftDef())");
        if (ability is TriggeredAbilityDef { If: ConditionDef.GiftWasPromised, When: TriggerDef.EntersSelf when } trigger
            && trigger == Destruction(when))
            return AbilitySourceCall.Needing(
                $"WithAbility(PermanentGiftFamily.Destruction(new TriggerDef.EntersSelf({DefinitionLiterals.SelfReference(when.PrintedReference, cardName)})))",
                "Majik.Core.CardText.Families");
        return null;
    }
}
