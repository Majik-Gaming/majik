using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>The batch and growth earned when its own source is declared as an attacker (CR 508.3a, 608.2c, 608.2h).</summary>
internal sealed class SelfAttackTokenValue : CombatForecastRule
{
    internal static SelfAttackTokenValue Instance { get; } = new();

    internal static bool Matches(EffectDef effect) => JoinedRow.IsCounterThenPowerTokens(effect)
        || effect is EffectDef.CreateCreatureTokens tokens && CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens)
        || effect is EffectDef.FlipCoins flip && flip.TokensPerWin() is not null;

    internal override bool ValuesDeclaration => true;

    internal override void Project(Permanent attacker, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source != attacker || attacker.Controller != actor || trigger.Definition is not { } frame) return;
        tally.InstructionValue += (int)(frame.Effect switch
        {
            EffectDef.Instructions { Steps: [EffectDef.PutCounters placement, EffectDef.CreateCreatureTokens tokens] }
                => TokenTriggerValue.CountedPoints(tokens, actor, attacker.GetEffectivePower() + CountersOn(attacker, actor, placement)),
            EffectDef.CreateCreatureTokens tokens when !CreatureTokenEffectFamily.CountsNonFaerieAttackers(tokens)
                => TokenTriggerValue.CountedPoints(tokens, actor,
                AmountForecast.For(tokens.Count, actor, source: attacker) ?? 0),
            EffectDef.FlipCoins flip when flip.TokensPerWin() is { } tokens => ExpectedWins(tokens, actor),
            _ => 0,
        });
    }

    internal override void AddDeclaration(TriggeredAbility trigger, Player actor, IReadOnlyList<AttackerDeclaration> attacks,
        IReadOnlyDictionary<object, List<AttackerDeclaration>>? targets, ref CombatForecastTally tally,
        ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (trigger.Source is not Permanent source || source.Controller != actor
            || !attacks.Any(attack => attack.Attacker == source)) return;
        if (trigger.Definition?.Effect is EffectDef.CreateCreatureTokens tokens
            && CreatureTokenEffectFamily.CountsNonFaerieAttackers(tokens))
            tally.InstructionValue += (int)TokenTriggerValue.CountedPoints(tokens, actor,
                attacks.Count(attack => !CurrentCharacteristics.HasSubtype(attack.Attacker, CardSubtype.Faerie)));
        if (trigger.Definition?.Effect is not EffectDef.Instructions { Steps: [EffectDef.PutCounters put, _] }) return;
        var count = CountersOn(source, actor, put);
        if (count > 0) DeclaredGroupValue.AddChange(source, new(count, count), ref changes);
    }

    internal static int CountersOn(Permanent source, Player putBy, EffectDef.PutCounters put)
    {
        var placement = new CounterAddIntent(source, put.Counter, put.Count) { PutBy = putBy };
        var replacements = source.Controller?.Replacements;
        if (!CountersService.CanPut(placement, replacements)) return 0;
        if (replacements?.Has<CounterAddIntent>() != true) return put.Count;
        // Use the same addition-before-multiplication preference as token previews (CR 616.1).
        foreach (var effect in replacements.Registered<CounterAddIntent>()
            .OfType<CounterAmountReplacement<CounterAddIntent>>()
            .Where(effect => !replacements.IsGatedByItsSource(effect))
            .OrderBy(effect => effect.Change == CounterAmountChange.Twice))
            if (effect.Applies(placement, [])) placement = effect.Replace(placement, [])!;
        return placement.Type == CounterType.PlusOnePlusOne ? placement.Amount : 0;
    }

    private static double ExpectedWins(EffectDef.CreateCreatureTokens tokens, Player actor) =>
        (3 * TokenTriggerValue.CountedPoints(tokens, actor, 1) + 3 * TokenTriggerValue.CountedPoints(tokens, actor, 2)
            + TokenTriggerValue.CountedPoints(tokens, actor, 3)) / 8;
}
