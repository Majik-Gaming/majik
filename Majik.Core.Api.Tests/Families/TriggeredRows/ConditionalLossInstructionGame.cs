using System.Globalization;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ConditionalLossInstructionGame : TriggerInstructionGame
{
    internal override string Id => "conditional-loss";
    internal override IReadOnlyList<string> Words => ["you lose 1 life if you don't control a Demon"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        const string prefix = "you lose ";
        var amount = int.Parse(words.AsSpan(prefix.Length, words.IndexOf(" life", StringComparison.Ordinal) - prefix.Length),
            CultureInfo.InvariantCulture);
        var hasDemon = you.Zones.Battlefield.CardsView.OfType<Permanent>().Any(card => card.HasSubtype(CardSubtype.Demon));
        return Life(game, seat => seat == you && !hasDemon ? -amount : 0);
    }
}
