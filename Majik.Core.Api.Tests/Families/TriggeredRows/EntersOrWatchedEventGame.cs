using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"When this creature enters and whenever you cast ..." (CR 603.2, 603.6a): the entry triggers once, then each
/// cast of the other event.</summary>
internal sealed class EntersOrWatchedEventGame : TriggerEventGame
{
    internal override string Id => "enters-or-watched";

    internal override bool ItNamesSource => true;

    internal override string? CopyEntersAgain(string head) =>
        "CR 104.4b, 707.2: the copy would have this ability and trigger on its own entry.";

    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    internal override IReadOnlyList<string> Heads =>
        ["When this creature enters and whenever you cast a spell with mana value 5 or greater"];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you, StepStateType.PreCombatMain);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        var big = new CastSpells.Spell("{5}", CardType.Instant, []);
        var small = big with { Cost = "{4}" };
        var casts = new[] { (you, big), (you, big), (you, small), (foe, big) }
            .Select((cast, index) => (cast.Item1, Card: CastSpells.Hold(game, cast.Item1, cast.Item2, index))).ToArray();
        foreach (var (player, card) in casts) await CastSpells.Cast(game, player, card);
        var happened = watch();
        await game.ResolveAsync();

        happened(3);
    }
}
