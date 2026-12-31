using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the stack object explicitly countered or the damage actually prevented (CR 615.1, 701.6a).</summary>
internal sealed record InteractionInstructionGame(string Words)
{
    internal const string Fog = "prevent all combat damage that would be dealt this turn";

    internal static InteractionInstructionGame? Read(string words)
    {
        var lower = char.ToLowerInvariant(words[0]) + words[1..];
        return lower.StartsWith("prevent all ", StringComparison.Ordinal) && lower.Contains(" this turn", StringComparison.Ordinal)
            || lower.StartsWith("counter target ", StringComparison.Ordinal) || DamageRedirectWords.IsCandidate(lower) ? new(lower) : null;
    }

    internal bool IsRedirect => DamageRedirectWords.IsCandidate(Words);
    internal bool IsShield => Words.StartsWith("prevent all ", StringComparison.Ordinal) || IsRedirect;

    internal BoardSpellGame.Board? Arrange(TestGame game, Player you, Permanent? source = null, Func<bool>? resolved = null)
    {
        var foe = game.Players.First(p => p != you);
        if (Words == Fog) return null;
        if (IsRedirect) return DamageRedirectSpellGame.ArrangeHits(game, [you], foe, Words, source, resolved);
        return IsShield
            ? PreventCombatDamageSpellGame.ArrangeDamage(game, [you], foe, Words, source, resolved)
            : CounterSpellGame.ArrangeCounter(game, you, foe, Words);
    }

    internal static void Prevented(TestGame game, Player you, int times)
    {
        var foe = game.Players.First(p => p != you);
        using var scope = game.Game.EnterScope();
        foreach (var (from, to) in new[] { (you, foe), (foe, you) })
        {
            var creature = (Permanent)game.Place(from, "Grizzly Bears");
            Assert.Equal(times > 0 ? 0 : 1, DamageFunnel.Deal(to, 1, creature, combat: true));
        }
    }
}
