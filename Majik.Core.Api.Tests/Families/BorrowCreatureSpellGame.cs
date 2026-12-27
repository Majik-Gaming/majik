using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BorrowCreatureSpellGame : BoardSpellGame
{
    internal override string Row => "borrow-creature";
    internal override string Words =>
        "gain control of target creature an opponent controls until end of turn. Untap that creature. It gains haste until end of turn";

    internal override IEnumerable<string> OtherWords =>
    [
        "gain control of target creature until end of turn. Tap it. It gains haste until end of turn",
        "gain control of target creature until end of turn. Untap it. It gains haste until end of turn. Suspect it",
        "gain control of target creature until end of turn. Untap it. It gains flying until end of turn",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var caster = casters[0];
        var creature = (Permanent)Put(game, foe, "Hill Giant");
        var ownCreature = (Permanent)Put(game, caster, "Llanowar Elves");
        var land = (Permanent)Put(game, foe, "Forest");
        Fx.Tap(creature, foe);
        Fx.Tap(ownCreature, caster);
        Fx.Tap(land, foe);
        var opponentOnly = words.Contains(" an opponent controls ", StringComparison.Ordinal);
        var pump = words.Contains("+X/+0", StringComparison.Ordinal) ? X
            : words.Contains("+2/+0", StringComparison.Ordinal) ? 2 : 0;
        // The copy resolves first. If it cannot take its controller's own creature, the original still can.
        var resolutions = opponentOnly ? casters.Count(c => c != foe) : casters.Count;
        var trample = words.Contains("trample", StringComparison.Ordinal);
        var menace = words.Contains("menace", StringComparison.Ordinal);

        return new Board(
            () => $"{creature.Controller!.Id} {creature.IsTapped} {creature.HasEffectiveKeyword("Haste")} "
                + $"{creature.GetEffectivePower()} {creature.HasEffectiveKeyword("Trample")} {creature.HasEffectiveKeyword("Menace")} "
                + $"{ownCreature.IsTapped} {land.IsTapped}",
            $"{caster.Id} False True {3 + (pump * resolutions)} {trample} {menace} True True")
        {
            Named = opponentOnly ? [creature] : [creature, ownCreature],
            Chosen = [creature],
        };
    }
}
