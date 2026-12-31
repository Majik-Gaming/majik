using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Temporary prohibitions from directly resolving instructions (CR 119.7, 514.2, 611.2a, 615.12).
/// Standing prohibitions on gaining life are read by <see cref="CantGainLifeFamily"/>.</summary>
internal sealed class TurnProhibitionRow : TriggerInstructionRow
{
    internal const string AllLife = "players can't gain life this turn";
    internal const string OpponentLife = "your opponents can't gain life this turn";
    internal const string DamagePrevention = "damage can't be prevented this turn";
    private const string UntilNextTurn = "until your next turn, ";
    private const string DamagedPlayer = CombatDamagedPlayerSelector.TargetWords;
    private const string ThisTurn = CombatDamagedPlayerSelector.ThisTurn;
    private const string Casting = " can't cast noncreature spells";

    internal override string Id => "turn-prohibition";
    internal override bool HasTriggerRoute => false;
    internal override InstructionExposure Exposure =>
        new(typeof(EffectDef.TurnProhibition), InstructionHost.Spell, [DamagePrevention]);
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.TurnProhibition { Action: ProhibitedAction.PreventDamage };
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        SliceInfo.Lower(phrase.Text) == DamagePrevention ? ReadWords(phrase, session) : null;
    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = [AllLife, OpponentLife, DamagePrevention];
    internal override bool Records(EffectDef effect) => effect is EffectDef.TurnProhibition;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.TurnProhibition { TargetSlot: null };
    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.TurnProhibition)?.TargetSlot;
    internal override TriggerOffer Needs(EffectDef effect) => TargetSlot(effect).HasValue ? TriggerOffer.Source : TriggerOffer.None;
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect).HasValue ? targets is [{ Filter: CombatDamagedPlayerSelector, Min: 1, Max: 1 }] : targets.Count == 0;

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        ReadWords(phrase, grammar) is EffectDef.TurnProhibition { TargetSlot: null } step ? step : null;

    internal static EffectDef? ReadWords(Phrase phrase, IGrammar grammar)
    {
        var words = SliceInfo.Lower(phrase.Text);
        return words switch
        {
            AllLife => new EffectDef.TurnProhibition(ProhibitedAction.GainLife, ProhibitionScope.All, DurationDef.UntilEndOfTurn),
            OpponentLife => new EffectDef.TurnProhibition(ProhibitedAction.GainLife, ProhibitionScope.Opponents, DurationDef.UntilEndOfTurn),
            DamagePrevention => new EffectDef.TurnProhibition(ProhibitedAction.PreventDamage, ProhibitionScope.All, DurationDef.UntilEndOfTurn),
            _ => ReadCasting(phrase with { Text = words }, grammar),
        };
    }

    private static EffectDef? ReadCasting(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text.AsSpan();
        if (words.Length <= UntilNextTurn.Length + DamagedPlayer.Length + ThisTurn.Length + Casting.Length
            || !words.StartsWith(UntilNextTurn + DamagedPlayer, StringComparison.Ordinal)
            || !words.EndsWith(ThisTurn + Casting, StringComparison.Ordinal)) return null;
        var reference = words[(UntilNextTurn.Length + DamagedPlayer.Length)..^(ThisTurn.Length + Casting.Length)].ToString();
        if (reference.Length == 0 || !SelfReference.IsWholeReference(reference, phrase.Card)) return null;
        return new EffectDef.TurnProhibition(ProhibitedAction.CastNoncreatureSpells, ProhibitionScope.Target,
            DurationDef.UntilYourNextTurn, grammar.DeclareTarget(CombatDamagedPlayerSelector.Target(reference)));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => Words(effect, renderer);

    internal static string? Words(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.TurnProhibition prohibition) return null;
        return prohibition.Action switch
        {
            ProhibitedAction.GainLife when prohibition.Scope == ProhibitionScope.All => AllLife,
            ProhibitedAction.GainLife => OpponentLife,
            ProhibitedAction.PreventDamage => DamagePrevention,
            ProhibitedAction.CastNoncreatureSpells when prohibition.TargetSlot is int slot =>
                UntilNextTurn + renderer.Target(slot).Description + Casting,
            _ => null,
        };
    }
}
