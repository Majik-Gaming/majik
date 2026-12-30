using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The second recipient must be controlled by the player named by the first slot (CR 601.2c, 608.2b).
/// The two slots are damaged in one event (CR 120.4).</summary>
internal sealed class LinkedDamageSpellRow : SpellInstructionRow
{
    internal const string Partition = "linked-damage";
    internal const string Landfall = "Landfall — If you had a land enter the battlefield under your control this turn, ";
    private const string Join = " and ";
    private const string Primary = "target player or planeswalker";
    private const string Linked = "target creature that player or that planeswalker's controller controls";
    private const string ThatPrimary = "that player or planeswalker";
    private const string ThatCreature = "that creature";
    private const string Instead = " instead";

    private static readonly TargetSpec FirstTarget = TargetSpec.PlayerOrPlaneswalker();
    private static readonly TargetSpec SecondTarget = TargetSpec.Creature().ControlledByPickOf(0);

    internal override string Id => Partition;
    internal override bool Candidate(string paragraph) => paragraph.EndsWith(Linked + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.EndsWith(Linked, StringComparison.Ordinal)
            || ReadPair(words.Text, words.Card?.Name, Primary, Linked) is not { } pair) return null;
        // Both indices are local to this paragraph. A paragraph with other targets uses its existing offset.
        var primary = grammar.DeclareTarget(FirstTarget);
        var related = grammar.DeclareTarget(SecondTarget.ControlledByPickOf(primary));
        return Pair(pair.Self, pair.First, pair.Second, primary, related);
    }

    internal override bool Accepts(SpellDef spell) => Takes(spell.Targets) && IsPair(spell.Effect);

    private static bool Takes(Seq<TargetSpec> targets) => targets is [var primary, var related]
        && primary == FirstTarget && related == SecondTarget;

    internal override string? Render(SpellDef spell, string self)
    {
        var damage = (EffectDef.DealDamageTogether)spell.Effect;
        // The citation reads back with the printed source saved by the instruction (CR 201.5).
        return PrintPair(damage, damage.First.PrintedSource ?? self, Primary, Linked);
    }

    internal static EffectDef.DealDamageTogether? ReadLandfall(string words, string self)
    {
        if (!words.EndsWith(Instead, StringComparison.Ordinal) || !words.StartsWith(Landfall, StringComparison.Ordinal))
            return null;
        return ReadPair(words[Landfall.Length..^Instead.Length], self, ThatPrimary, ThatCreature)
            is { } pair ? Pair(pair.Self, pair.First, pair.Second, 0, 1) : null;
    }

    internal static string? RenderLandfall(SpellDef spell, EffectDef.InsteadIf choice, string self)
    {
        if (choice.If is not ConditionDef.LandEnteredUnderYourControl
            || !Takes(spell.Targets) || !IsPair(choice.Usually) || !IsPair(choice.Instead)) return null;
        return PrintPair((EffectDef.DealDamageTogether)choice.Usually, self, Primary, Linked)
            + ConditionedSpellRow.BasisSeparator + Landfall
            + PrintPair((EffectDef.DealDamageTogether)choice.Instead, self, ThatPrimary, ThatCreature) + Instead;
    }

    private static (string Self, QuantityDef.Fixed First, QuantityDef.Fixed Second)? ReadPair(
        string words, string? name, string primary, string linked)
    {
        var join = words.IndexOf(Join, StringComparison.Ordinal);
        if (join < 0 || SourceDamagePhrase.Read(words[..join]) is not
                ({ } self, QuantityDef.Fixed first, var recipient)
            || self != name || recipient != primary
            || SourceDamagePhrase.Read(self + SourceDamagePhrase.Deals + words[(join + Join.Length)..]) is not
                (_, QuantityDef.Fixed second, var other) || other != linked) return null;
        return (self, first, second);
    }

    private static EffectDef.DealDamageTogether Pair(string self, QuantityDef.Fixed first, QuantityDef.Fixed second,
        int primary, int related) =>
        new(new(new Affected.Target(primary), first) { PrintedSource = self }, new(new Affected.Target(related), second));

    private static bool IsPair(EffectDef effect) => effect is EffectDef.DealDamageTogether
    {
        First: { Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            PrintedSource.Length: > 0, Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, Players: DamagedPlayers.None },
        Second: { Recipient: Affected.Target { Slot: 1, Distributive: false, JoinedSource: null },
            PrintedSource: null, Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, Players: DamagedPlayers.None },
    };

    private static string PrintPair(EffectDef.DealDamageTogether damage, string self, string primary, string linked) =>
        SourceDamagePhrase.Print(self, damage.First.Amount, primary) + Join
        + DefinitionLiterals.Number(((QuantityDef.Fixed)damage.Second.Amount).Value) + SourceDamagePhrase.To + linked;
}
