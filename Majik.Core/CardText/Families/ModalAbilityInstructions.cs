using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A mode is an instruction in its host's context with target slots of its own (CR 603.3c–d, 700.2).</summary>
internal static class ModalAbilityInstructions
{
    internal const string Bullet = " • ";

    private static readonly (string Words, int Min, int? Max, int? Count)[] Headers =
    [
        ("choose one", 1, 1, null),
        ("choose up to one", 0, 1, null),
        ("choose one or both", 1, 2, 2),
        ("choose one or more", 1, null, null),
        ("choose two", 2, 2, null),
    ];

    internal static TriggeredAbilityDef? ReadTrigger(Phrase phrase, TriggerDef trigger, string text,
        string? word, ConditionDef? condition)
    {
        if (TriggerProduct.EventOf(trigger) is not { } on
            || condition is not null && !TriggerProduct.Asks(on, trigger, condition)) return null;

        var modal = Read(text, printed =>
        {
            var sentence = printed[..^1];
            var session = Grammar.Engine.Start(phrase.Card);
            var words = TriggerProduct.EffectWords(SliceInfo.Lower(sentence), phrase.Card, trigger, condition);
            var effect = TriggerProduct.ReadOwnWords(words, session)
                ?? session.Read<EffectDef>(NodeKind.Effect, words)
                ?? session.Read<EffectDef>(NodeKind.Effect, words with { Text = sentence })
                ?? TriggerProduct.ReadExposed(words, session, trigger)
                ?? InstructionRows.Read(words, session, InstructionHost.TriggerMode, TriggerProduct.OffersOf(on, trigger));
            if (effect is null) return null;
            var targets = new Seq<TargetSpec>(session.Targets.ToArray());
            var frame = new TriggeredAbilityDef(trigger, effect, targets) { If = condition, FunctionsIn = on.FunctionsIn };
            if (InstructionFor(frame) is not { } row
                || !TriggerProduct.Allows(on, trigger, row, effect, targets, condition)
                || TextOf(row, effect, targets) != printed) return null;
            return new ModeDef(printed, targets, effect);
        });

        return modal is null ? null : new TriggeredAbilityDef(trigger, modal)
        {
            If = condition, Word = word, FunctionsIn = on.FunctionsIn,
        };
    }

    private static string? TextOf(TriggerInstructionRow row, EffectDef effect, Seq<TargetSpec> targets)
    {
        try
        {
            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(targets);
            var text = row.Render(effect, renderer)
                ?? InstructionRows.Render(effect, renderer)
                ?? renderer.Render(NodeKind.Effect, effect);
            return SliceInfo.Sentence(text) + ".";
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static EffectDef.Modal? Read(string text, Func<string, ModeDef?> readMode)
    {
        const string divider = " —" + Bullet;
        var split = text.IndexOf(divider, StringComparison.Ordinal);
        if (split < 0) return null;
        foreach (var header in Headers)
        {
            if (!text.AsSpan(0, split).SequenceEqual(header.Words)) continue;
            var parts = text[(split + divider.Length)..].Split(Bullet, StringSplitOptions.None);
            if (parts.Length < 2 || header.Count is { } count && count != parts.Length) return null;
            var modes = new ModeDef[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length < 2 || !parts[i].EndsWith('.') || readMode(parts[i]) is not { } mode) return null;
                modes[i] = mode;
            }
            return new EffectDef.Modal(header.Min, header.Max ?? parts.Length, Seq.Of(modes));
        }
        return null;
    }

    internal static bool HasModes(ReadOnlySpan<char> text) => text.Contains(Bullet, StringComparison.Ordinal);

    internal static TriggerInstructionRow? InstructionFor(TriggeredAbilityDef frame) =>
        TriggerProduct.InstructionFor(frame) ?? (TriggerProduct.EventOf(frame.When) is { } on
            ? InstructionRows.Of(frame.Effect, frame.Targets, InstructionHost.TriggerMode, TriggerProduct.OffersOf(on, frame.When))
            : null);

    internal static bool Matches(TriggeredAbilityDef frame) =>
        frame is { Targets.Count: 0, Effect: EffectDef.Modal modal, Optional: false, EachModeOncePerTurn: false }
        && TriggeredAbilityDef.CanBindModes(modal) && TriggerProduct.EventOf(frame.When) is { } on
        && frame.FunctionsIn == on.FunctionsIn && (frame.If is null || TriggerProduct.Asks(on, frame.When, frame.If))
        && modal.Modes.All(mode => InstructionFor(
                new TriggeredAbilityDef(frame.When, mode.Effect, mode.Targets) { If = frame.If }) is { } row
            && TriggerProduct.Allows(on, frame.When, row, mode.Effect, mode.Targets, frame.If)
            && TextOf(row, mode.Effect, mode.Targets) == mode.Text);
}
