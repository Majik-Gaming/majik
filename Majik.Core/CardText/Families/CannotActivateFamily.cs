using Majik.Core.Layers;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.5 and 605.1a. A live group of permanents, or the linked name (CR 607.2d)
/// in every zone, supplies the sources that can't activate their abilities.</summary>
public sealed class CannotActivateFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "cant-activate";
    private const string Prefix = "Activated abilities of ";
    private const string Block = " can't be activated";
    internal const string ManaException = " unless they're mana abilities";
    private const string ChosenSourcePhrase = "sources with the chosen name";
    private const string Opponents = " your opponents control";

    public CannotActivateFamily() : base(FamilyName, "CR 602.5", "CR 605.1a", "CR 607.2d") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693406" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix, Block];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        if (Parse(text) is not { } frame || frame.ChosenName && !AsEntersChoiceFamily.ChoosesOnce(card, "a card name"))
            return null;
        return new(Name, text.Replace(',', '^'));
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && Parse(reading.Parameters.Replace('^', ',')) is not null
            ? reading.Parameters.Replace('^', ',') : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family == Name
        && Parse(reading.Parameters.Replace('^', ',')) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static ActivationRestrictionDef? Parse(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var end = text.IndexOf(Block, Prefix.Length, StringComparison.Ordinal);
        if (end < 0) return null;
        var suffix = text[(end + Block.Length)..];
        if (suffix is not ("." or ManaException + ".")) return null;
        var sources = text[Prefix.Length..end];
        if (sources == ChosenSourcePhrase) return new(null, suffix == ".", ChosenName: true);

        var opponents = sources.EndsWith(Opponents, StringComparison.Ordinal);
        if (opponents) sources = sources[..^Opponents.Length];
        var nouns = sources.Replace(", and ", ", ", StringComparison.Ordinal)
            .Replace(" and ", ", ", StringComparison.Ordinal).Split(", ", StringSplitOptions.None);
        var list = nouns.Length switch
        {
            1 => nouns[0],
            2 => string.Join(" and ", nouns),
            _ => string.Join(", ", nouns[..^1]) + ", and " + nouns[^1],
        };
        if (list != sources || nouns.Distinct(StringComparer.Ordinal).Count() != nouns.Length) return null;
        ObjectFilter? group = null;
        foreach (var noun in nouns)
        {
            if (PermanentPhrase.Read(noun, plural: true) is not { Whose: TriggerPlayer.APlayer, What: var filter }
                || TargetSpecSource.WriteFilter(filter) is null) return null;
            group = group is null ? filter : group | filter;
        }

        if (group is null) return null;
        return new(opponents ? group & ObjectFilter.AnOpponentControls : group, suffix == ".");
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivationRestrictionDef frame && Write(frame) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", "Majik.Core.Definitions", "Majik.Core.Targeting", "Majik.Core.Cards.Types")
            : null;

    internal static string? Write(ActivationRestrictionDef frame) =>
        (frame.Permanents is null ? "null" : TargetSpecSource.WriteFilter(frame.Permanents)) is { } filter
            ? $"new ActivationRestrictionDef({filter}, {(frame.AlsoMana ? "true" : "false")}, {(frame.ChosenName ? "true" : "false")})"
            : null;
}
