using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttacksAloneEventGame : TriggerEventGame
{
    internal const string Head = "Whenever a creature you control attacks alone";
    internal override string Id => "attacks-alone";
    // Explicit product pairs exercise this narrower declaration; card rows cover its printed variants.
    internal override IReadOnlyList<string> Heads => [];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = InstructionGame.Opponent(game, you);
        var first = Creature(game, you);
        var later = Creature(game, you);
        await Declare(game, you, (first, foe));
        var check = watch();
        game.Game.Combat!.PutAttacking(later, AttackTarget.Player(foe));
        await game.ResolveAsync();
        check(1);
    }
}

internal sealed class DeclaredGroupEventGame : TriggerEventGame
{
    internal const string Head = "Whenever you attack a player";
    internal override string Id => "declared-attack-group";
    internal override IReadOnlyList<string> Heads => [];
    internal override bool NamesPlayer(string head) => true;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var defenders = game.Players.Where(player => player != you).ToArray();
        await Declare(game, you, (Creature(game, you), defenders[0]), (Creature(game, you), defenders[0]),
            (Creature(game, you), defenders[^1]));
        var check = watch();
        await game.ResolveAsync();
        check(defenders.Length == 1 ? 1 : 2);
    }
}

internal sealed class DeclaredAttackersChangeInstructionGame : TriggerInstructionGame
{
    internal const string WordsInGame = "they gain indestructible until end of turn";
    internal override string Id => "declared-attackers-change";
    internal override IReadOnlyList<string> Words => [WordsInGame];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is AnyAttackEventGame or YouAttackEventGame or OpponentAttackEventGame or DeclaredGroupEventGame
            ? null : "CR 508.3d: the event does not supply a cohort of declared attackers.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        WatchAttackers(game, source, goaded: false, birds: false);

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => WatchAttackers(game, source,
            goaded: head == GoadedDeclarationInAGameTests.Head, birds: head == YouAttackEventGame.Birds);

    private static Action<int> WatchAttackers(TestGame game, Permanent source, bool goaded, bool birds)
    {
        var subjects = game.Game.Combat!.AttackingCreatures()
            .Select(attacker => (Attacker: attacker, Matches:
                (!goaded || Majik.Core.Game.Game.GoadersOf(attacker) != 0)
                && (!birds || attacker.Subtypes.Contains(CardSubtype.Bird)))).ToArray();
        return times =>
        {
            Assert.NotEmpty(subjects);
            Assert.All(subjects, subject => Assert.Equal(times > 0 && subject.Matches, subject.Attacker.HasEffectiveKeyword("Indestructible")));
            Assert.False(source.HasEffectiveKeyword("Indestructible"));
        };
    }
}
