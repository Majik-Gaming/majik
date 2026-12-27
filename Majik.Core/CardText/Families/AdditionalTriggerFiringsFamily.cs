using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.2d, 611.3a: more firings of a permanent's ability when its actual cause meets a rule.</summary>
public sealed class AdditionalTriggerFiringsFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string FamilyName = "additional-trigger-firings";
    private const string Start = "If ";
    private const string End = " causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time.";
    private const string CastWords = "you casting or copying an instant or sorcery spell";
    private static readonly LineReading CastReading = new(FamilyName, "your instant or sorcery cast or copy");

    private sealed record MoveWords(string Cause, TriggerCountObjects Objects,
        TriggerPlayer Whose = TriggerPlayer.APlayer, bool IncludesDeparture = false)
    {
        internal RuleEffects.TriggerCountFrame Frame() => RuleEffects.StaticBattlefieldTriggerCount(Objects, Whose, IncludesDeparture);
    }

    private static readonly MoveWords[] Moves =
    [
        new("a land entering", TriggerCountObjects.Land),
        new("a land entering the battlefield", TriggerCountObjects.Land),
        new("a permanent entering", TriggerCountObjects.Permanent),
        new("a permanent entering the battlefield", TriggerCountObjects.Permanent),
        new("an artifact or creature entering", TriggerCountObjects.Artifact | TriggerCountObjects.Creature),
        new("an artifact or creature entering the battlefield", TriggerCountObjects.Artifact | TriggerCountObjects.Creature),
        new("a land or Bird you control entering the battlefield", TriggerCountObjects.Land | TriggerCountObjects.Bird, TriggerPlayer.You),
        new("a legendary permanent or an artifact entering or leaving the battlefield",
            TriggerCountObjects.Legendary | TriggerCountObjects.Artifact, IncludesDeparture: true),
    ];

    protected override IReadOnlyList<string> RequiredWords { get; } = ["that ability triggers an additional time."];
    protected override bool ReadsInsetFaces => true;

    public AdditionalTriggerFiringsFamily() : base(FamilyName, "CR 603.2d", "CR 603.6a", "CR 603.10a", "CR 611.3a", "CR 613.11") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=357973236",
            Form = ProofForm.Scenarios,
        };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is not { Faces.Count: 0 } || !LineText.HasOneFace(card)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || !text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal))
            return null;

        var words = text[Start.Length..^End.Length];
        if (words == CastWords) return CastReading;
        return MoveOf(words) is not null ? new(FamilyName, words) : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading == CastReading) return Start + CastWords + End;
        return MoveOf(reading.Parameters) is { } move ? Start + move.Cause + End : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading == CastReading) return Seq.Of<AbilityDef>(RuleEffects.StaticCastOrCopyTriggerCount());
        return MoveOf(reading.Parameters) is { } move ? Seq.Of<AbilityDef>(move.Frame()) : null;
    }

    private static MoveWords? MoveOf(string words)
    {
        foreach (var move in Moves)
            if (move.Cause == words) return move;
        return null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.TriggerCountFrame { Change: TriggerCountChange.AddOne } frame) return null;
        if (frame.Cause is TriggerCountCause.InstantOrSorceryCastOrCopy)
            return AbilitySourceCall.Needing("WithAbility(RuleEffects.StaticCastOrCopyTriggerCount())", "Majik.Core.Effects");
        if (frame.Cause is not TriggerCountCause.BattlefieldMove move) return null;

        var objects = "TriggerCountObjects." + move.Objects.ToString().Replace(", ", " | TriggerCountObjects.", StringComparison.Ordinal);
        var whose = move.Whose == TriggerPlayer.APlayer ? "" : $", TriggerPlayer.{move.Whose}";
        var departure = move.IncludesDeparture ? ", includesDeparture: true" : "";
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticBattlefieldTriggerCount({objects}{whose}{departure}))",
            "Majik.Core.Definitions", "Majik.Core.Effects", "Majik.Core.Layers");
    }
}
