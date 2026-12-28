using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A permanent's own "When ~ leaves the battlefield, ... the exiled card ..." (CR 603.6c, 607.2a, 400.7, 109.5): a trigger
/// that looks back at the permanent as it left for any zone (<see cref="TriggerDef.LeavesSelf"/>) and reads the cards that
/// object exiled. Read: "put the exiled card into its owner's hand" (<see cref="EffectDef.ReturnExiledToHand"/>, the card
/// hideaway hid, CR 702.75a) and "return the exiled card(s) to the battlefield under its owner's / their owners' control"
/// (<see cref="EffectDef.ReturnExiledToBattlefield"/>, the cards a linked exile of the same face took,
/// <see cref="ExileLinkage"/>). "All cards exiled with it", "each", a choice, a filter or another zone are other lines.
/// The parameter is "this" or the words' own name.
/// </summary>
public sealed class LeavesReturnExiledFamily : WholeLineFamily, IAbilitySourceWriter, IReadsExiled
{
    public LeavesReturnExiledFamily() : base("leaves-return-exiled", "CR 603.6c", "CR 607.2a", "CR 400.7") =>
        Info = Info with { Item = "Majik-Gaming/majik#5662" };

    private const string Lead = "When ~ leaves the battlefield, ";

    private static readonly (string Parameter, string Words, bool CreatureOnly)[] Wordings =
    [
        ("this", "put the exiled card into its owner's hand.", true),
        ("card-to-battlefield", "return the exiled card to the battlefield under its owner's control.", false),
        ("cards-to-battlefield", "return the exiled cards to the battlefield under their owners' control.", false),
    ];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // Every line of every card is asked: one that says nothing of an exiled card is turned down before anything is built.
        if (card is null || !text.Contains("the exiled card", StringComparison.Ordinal) || !LineText.HasOneFace(card)) return null;
        var line = Normalised(LineText.Bare(text), card);
        foreach (var (parameter, words, creatureOnly) in Wordings)
            if (line == Lead + words && (!creatureOnly || LineText.IsA(card, "Creature")))
                return new LineReading(Name, parameter, OwnName);
        return null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self != OwnName || reading.Rest is not null) return null;
        foreach (var (parameter, words, _) in Wordings)
            if (parameter == reading.Parameters) return Lead.Replace("~", OwnName, StringComparison.Ordinal) + words;
        return null;
    }

    protected override string? SelfOf(CardEntity? card) => card is null ? null : OwnName;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Ability(reading.Parameters));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => ability switch
    {
        TriggeredAbilityDef { When: TriggerDef.LeavesSelf, Effect: EffectDef.ReturnExiledToHand, Targets.Count: 0 }
            => Written(nameof(EffectDef.ReturnExiledToHand)),
        TriggeredAbilityDef { When: TriggerDef.LeavesSelf, Effect: EffectDef.ReturnExiledToBattlefield { RequiredType: null, OwnedByController: false }, Targets.Count: 0 }
            => Written(nameof(EffectDef.ReturnExiledToBattlefield)),
        _ => null,
    };

    private static AbilitySourceCall Written(string effect) =>
        new($"WithAbility(new TriggeredAbilityDef(new TriggerDef.LeavesSelf(), new EffectDef.{effect}()))");

    /// <summary>The triggered frame of one wording, on the look-back leaves condition, with the effect that reads the link.</summary>
    private static TriggeredAbilityDef Ability(string parameter) => new(new TriggerDef.LeavesSelf(),
        parameter == "this" ? new EffectDef.ReturnExiledToHand() : new EffectDef.ReturnExiledToBattlefield());
}
