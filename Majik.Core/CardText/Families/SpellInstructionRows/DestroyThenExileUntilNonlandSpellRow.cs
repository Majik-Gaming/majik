using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class DestroyThenExileUntilNonlandSpellRow : SpellInstructionRow
{
    internal const string Partition = "destroy-then-exile-until-nonland";
    private const string Prefix = "destroy ";
    private const string Rider = ". If that permanent is destroyed this way, its controller exiles cards from the top of their library until they exile a nonland card, then they may cast that card without paying its mana cost";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Destroy target ", StringComparison.Ordinal)
        && paragraph.Contains(". If that permanent is destroyed this way, ", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Prefix, StringComparison.Ordinal) || !words.Text.EndsWith(Rider, StringComparison.Ordinal))
            return null;

        var target = words.Text[Prefix.Length..^Rider.Length];
        return RemovalPhrase.Read(words, target, grammar) is { Distributive: false } who
            ? new EffectDef.DestroyThenExileUntilNonland(who)
            : null;
    }

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [{ Min: 1, Max: 1, EachOpponent: false, Filter: ZoneSelector { Zone: ZoneType.Battlefield } }],
        Effect: EffectDef.DestroyThenExileUntilNonland
        {
            Who: { Slot: 0, Distributive: false, JoinedSource: null, NoEach: false },
        },
    };

    internal override string? Render(SpellDef spell) => Prefix + TargetPhraseFamily.Print(spell.Targets[0]) + Rider;
}
