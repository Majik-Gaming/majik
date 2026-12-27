using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>
/// CR 608.2g — "you may cast one of them without paying its mana cost", done while the ability that
/// says so resolves, or not at all.
/// </summary>
[CastsWhileResolving]
internal static class FreeCast
{
    /// <summary>A free resolving cast with no mana-value limit (CR 118.9, 608.2g).</summary>
    internal static EffectCast Unrestricted => EffectCast.WithoutPaying();

    /// <summary>Show <paramref name="caster"/> the <paramref name="cards"/> and let them cast one that
    /// could be cast now. Nothing is asked when none could.</summary>
    public static async ValueTask MayCastOneAsync(
        ResolutionContext context, Player caster, IReadOnlyList<ICard> cards, string prompt)
    {
        if (context.Game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot }) return;
        var free = Unrestricted;
        var castable = cards.Where(c => whyNot(caster, c, free) is null).ToList();
        var picked = await RevealAndChoose.ChooseAmongRevealedAsync(
            context, caster, cards, castable, optional: true, prompt).ConfigureAwait(false);
        if (picked is not null && !caster.HasLost)
            await cast(caster, picked, free, context.Ct).ConfigureAwait(false);
    }
}
