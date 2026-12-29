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
        if (request is not { MaxTargets: 1, Effect: EffectDef.WhereX effect }) return null;
        var copy = request.CopyRetarget?.Card as Card;
        var origin = request as CountedDamageTargetRequest;
        // A prompt without an identifiable damage source falls through to the source-independent ranking.
        if ((copy ?? origin?.Source) is not { } source) return null;
        var spell = copy is not null || origin?.SourceIsSpell == true;
        var exact = origin?.SourceObject;
        var permanent = !spell && (exact is null || exact == source.Ref) ? source as Permanent : null;
        if (InstructionWorth.DamageAmount(effect, self, spell ? source : null, permanent) is not { } amount) return null;
        var knownSource = !spell && exact is { } named ? DamageSourceInfo.Of(source, named) : DamageSourceInfo.Of(source);
        if (knownSource is null) return null;
        var target = CountedDamageWorth.Best(self, source, amount, request.LegalCandidates, sourceInfo: knownSource);
        return target is not null ? [target] : request.MinTargets == 0 ? [] : null;
    }
}
