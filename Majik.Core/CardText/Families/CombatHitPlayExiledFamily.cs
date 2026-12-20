using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's combat hit may play one card linked to the same source. The link's existence is
/// the intervening condition (CR 603.4, 607.2a, 607.3), independent of whether a card can be played.</summary>
public sealed class CombatHitPlayExiledFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "combat-hit-play-exiled";
    private const string One = "one";
    private const string Tail = ", if there are cards exiled with it, you may play one of them without paying its mana cost.";

    public CombatHitPlayExiledFamily() : base(FamilyName, "CR 305.2b", "CR 305.3", "CR 603.4", "CR 607.2a", "CR 607.3", "CR 608.2g", "CR 702.75a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349265918",
        };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!text.EndsWith(Tail, StringComparison.Ordinal) || printed.Face is not null || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature"))
            return null;

        var grammar = Grammar.Engine.Start(card);
        var phrase = new Phrase(text[..^Tail.Length], card);
        return grammar.Read<TriggerDef>(NodeKind.Trigger, phrase) is TriggerDef.CombatDamageSelf
            { To: TriggerPlayer.APlayer, PrintedReference: { } self } hit && Print(hit) == text
            ? new LineReading(Name, One, self)
            : null;
    }

    private static TriggerDef.CombatDamageSelf? TriggerOf(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: One, Self: { Length: > 0 } self, Rest: null } && self != OwnName
            ? new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, self)
            : null;

    private static TriggeredAbilityDef Frame(TriggerDef.CombatDamageSelf hit) =>
        new(hit, new EffectDef.PlayExiledCard { AtMostOne = true }) { If = new ConditionDef.HasLinkedExiledCards() };

    private static string Print(TriggerDef.CombatDamageSelf hit) =>
        Grammar.Engine.Start().Render(NodeKind.Trigger, hit) + Tail;

    protected override string? PrintLine(LineReading reading) => TriggerOf(reading) is { } hit ? Print(hit) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TriggerOf(reading) is { } hit ? Seq.Of<AbilityDef>(Frame(hit)) : null;

    private static TriggerDef.CombatDamageSelf? Owns(AbilityDef ability) =>
        ability is TriggeredAbilityDef { When: TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer, PrintedReference: not null } hit } frame
        && frame == Frame(hit) ? hit : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Owns(ability) is { } hit ? Print(hit) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (Owns(ability) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf((TriggeredAbilityDef)ability, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces])
            : null;
    }
}
