using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Untap all creatures you control", "after this phase, there is an additional combat phase", and the two
/// together (CR 500.8, 608.2c, 701.26b): the group is picked as the ability resolves and untapped at once, then the
/// combat phase is booked.</summary>
internal sealed class UntapGroupRow : TriggerInstructionRow
{
    private const string Untap = "untap ";
    private const string Combat = "after this phase, there is an additional combat phase";
    private const string Then = ". After this phase, there is an additional combat phase";
    private const string AndThen = " and after this phase, there is an additional combat phase";

    // The groups the instruction is played with.
    private static readonly IReadOnlyList<string> Groups =
    [
        "all creatures you control", "all other creatures you control", "each creature you control",
        "all nonland permanents you control", "all lands you control", "all attacking creatures", "all creatures and lands",
    ];

    internal override string Id => "untap-group";

    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.Untap { Who: Affected.Each } && Matches(effect);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session && Read(phrase, session) is EffectDef.Untap untap ? untap : null;

    internal override bool UsesOnlyController => true;

    internal override bool Joins(EffectDef effect) => false;

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.Untap { Who: Affected.Each } or EffectDef.AdditionalCombat { CombatAndMainAfterThisMain: false }
        || effect is EffectDef.Sequence { Steps: [EffectDef.Untap { Who: Affected.Each },
            EffectDef.AdditionalCombat { CombatAndMainAfterThisMain: false }] };

    internal override bool Matches(EffectDef effect) => Records(effect)
        && (GroupOf(effect) is not { } group
            || AffectedGroupFamily.PrintInstructionGroup(group) is { } words && Groups.Contains(words));

    private static Affected.Each? GroupOf(EffectDef effect)
    {
        var untap = effect is EffectDef.Sequence { Steps: [var first, _] } ? first : effect;
        return untap is EffectDef.Untap { Who: Affected.Each group } ? group : null;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text == Combat) return new EffectDef.AdditionalCombat();
        if (!text.StartsWith(Untap, StringComparison.Ordinal)) return null;
        var rest = text[Untap.Length..];
        var tail = rest.EndsWith(Then, StringComparison.Ordinal) ? Then
            : rest.EndsWith(AndThen, StringComparison.Ordinal) ? AndThen : "";
        var words = rest[..^tail.Length];
        if (!Groups.Contains(words) || AffectedGroupFamily.ReadSweepGroup(words, phrase.Card) is not { } group)
            return null;
        var untap = new EffectDef.Untap(group);
        return tail.Length == 0 ? untap
            : new EffectDef.Sequence(Seq.Of<EffectDef>(untap, new EffectDef.AdditionalCombat()));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.AdditionalCombat) return Combat;
        if (GroupOf(effect) is not { } group || AffectedGroupFamily.PrintInstructionGroup(group) is not { } words)
            return null;
        return Untap + words
            + (effect is EffectDef.Untap ? "" : words.Contains(" other ", StringComparison.Ordinal) ? AndThen : Then);
    }
}
