using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CountedDamageTargets() : TargetChoice(84, 64, 64)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request is { MaxTargets: 1, DamageForecastSource: { } damageSource, FixedDamageForecast: { } fixedAmount }
            && CountedDamageWorth.Best(self, damageSource, fixedAmount, request.LegalCandidates, proposedSpell: true) is { } fixedTarget)
            return [fixedTarget];
        if (request is not CountedDamageTargetRequest { MaxTargets: 1, Instruction: var effect } origin) return null;
        var copy = request.CopyRetarget?.Card as Card;
        // A prompt without an identifiable damage source falls through to the source-independent ranking.
        if ((copy ?? origin.Source) is not { } source) return null;
        var spell = copy is not null || origin.SourceIsSpell == true;
        var exact = origin.SourceObject;
        var permanent = !spell && (exact is null || exact == source.Ref) ? source as Permanent : null;
        if (InstructionWorth.DamageAmount(effect, self, spell ? source : null, permanent) is not { } amount) return null;
        var knownSource = !spell && exact is { } named ? DamageSourceInfo.Of(source, named) : DamageSourceInfo.Of(source);
        if (knownSource is null) return null;
        var target = CountedDamageWorth.Best(self, source, amount, request.LegalCandidates, sourceInfo: knownSource,
            proposedSpell: spell && StandingDamageForecast.Active(self));
        return target is not null ? [target] : request.MinTargets == 0 ? [] : null;
    }
}
