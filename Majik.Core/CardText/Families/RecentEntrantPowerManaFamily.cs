using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>CR 107.2, 605.3b, 608.2h. Tap for one printed kind of mana in an amount equal to the greatest power among recent entrants.</summary>
public sealed class RecentEntrantPowerManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "recent-entrant-power-mana";
    private const string Head = "{T}: Add an amount of ";
    private const string Middle = " equal to the greatest power among ";
    private const string Symbols = "WUBRGC";

    public RecentEntrantPowerManaFamily() : base(FamilyName, "CR 107.2", "CR 400.7", "CR 605.3b", "CR 608.2h")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Middle, " entered "];

    protected override LineReading? ReadLine(string text, CardEntity? card) => ReadFrame(text) is not null
        ? new LineReading(Name, text.Replace(",", "%2C", StringComparison.Ordinal)) : null;

    protected override string? PrintLine(LineReading reading) =>
        ReadFrame(reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal)) is { } frame ? Words(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is { } text && ReadFrame(text) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static TapManaDef? ReadFrame(string text)
    {
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !EntryHistoryPhrase.EndsSentence(text)
            || text.Length <= Head.Length + 3 || !text.AsSpan(Head.Length + 3).StartsWith(Middle, StringComparison.Ordinal)
            || text[Head.Length] != '{' || text[Head.Length + 2] != '}') return null;
        var color = Symbols.IndexOf(text[Head.Length + 1]);
        if (color < 0 || CountNoun.BattlefieldGroup(CountNoun.Read(text[(Head.Length + 3 + Middle.Length)..^1],
                plural: true, asItResolves: true)) is not { Filter: ObjectFilter.And(_, ObjectFilter.EnteredThisTurn) } group)
            return null;
        var frame = new TapManaDef(default, Counted: new(new QuantityDef.InView(Quantity.GreatestPower(group)), (ManaColor)color));
        return Words(frame) == text ? frame : null;
    }

    private static string? Words(TapManaDef frame)
    {
        if (frame.Counted is not { Amount: var amount, Type: { } type, Lasts: ManaDuration.Step }
            || (int)type < 0 || (int)type >= Symbols.Length || ManaRead.GreatestEntrantPower(amount) is not { Selector: ZoneSelector group }
            || AffectedGroupFamily.PrintBattlefieldCount(new Affected.Each(group)) is not { } groupWords) return null;
        return $"{Head}{{{Symbols[(int)type]}}}{Middle}{groupWords}.";
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Counted: { Type: { } type, Amount: var amount } } frame
            || Words(frame) is not { } words || ReadFrame(words) != frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return amount.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility(new TapManaDef(default, Counted: new({source}, ManaColor.{type})))",
                ["Majik.Core.ValueObjects", .. writer.Namespaces]) : null;
    }
}
