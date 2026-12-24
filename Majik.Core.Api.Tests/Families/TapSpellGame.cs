using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the tap row: what the words name may be chosen, as many as they allow, and each chosen one
/// becomes tapped and no other (CR 115.1a, 701.26a).</summary>
internal sealed class TapSpellGame : BoardSpellGame
{
    internal override string Row => "tap";
    internal override string Words => "tap up to two target creatures";
    internal override IEnumerable<string> OtherWords =>
        ["tap all creatures", "untap up to two target creatures", "tap target creature and put a stun counter on it"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        TapSpellBoard.Of(game, casters, foe, words);
}
