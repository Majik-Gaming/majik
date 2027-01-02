using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Combat.Declarations;
using BlockRequest = Majik.Core.Combat.BlockRequest;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BlockChangeEventGame : TriggerEventGame
{
    private const string WatchBlocker = "Whenever a creature you control blocks";
    private const string WatchAttacker = "Whenever this creature becomes blocked";
    private const string WatchPair = WatchAttacker + " by a creature";
    private const string WatchUnblocked = "Whenever this creature attacks and isn't blocked";
    private const string WatchEither = "Whenever this creature blocks or becomes blocked by a creature";

    internal override string Id => BlockChangeRow.Name;
    internal override IReadOnlyList<string> Heads => [WatchBlocker, WatchAttacker, WatchPair, WatchUnblocked];
    internal override bool PlaysPrintedHead(string head) => head == WatchEither || base.PlaysPrintedHead(head);
    internal override bool ItNamesSourceFor(string head) => head != WatchBlocker;

    internal static bool NamesOtherCreature(string head) => head is WatchBlocker or WatchPair;

    internal static IReadOnlyList<Permanent> NamedCreatures(TestGame game, Permanent source, string head) =>
        head == WatchBlocker ? game.Game.Combat!.BlockingCreatures() : game.Game.Combat!.BlockersOf(source);

    internal static IReadOnlyList<Permanent> PronounSubjects(TestGame game, Permanent source, string head, string words) =>
        head == WatchBlocker || head == WatchPair && words.StartsWith("that creature", StringComparison.Ordinal)
            ? NamedCreatures(game, source, head) : [source];

    internal static bool NamesDefender(string head) => head != WatchBlocker;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = game.Players.Last(seat => seat != you);
        if (head == WatchEither)
        {
            await SelfMeetsCreatureInCombatEventGame.Combat(game, you, other, source, Creature(game, other),
                Majik.Core.StateMachine.StepStateType.DeclareBlockers, watch);
            return;
        }
        var attacker = head == WatchBlocker ? other : you;
        var defender = head == WatchBlocker ? you : other;
        var subject = head == WatchBlocker ? Creature(game, attacker) : source;
        var secondAttacker = Creature(game, attacker);
        var firstBlocker = Creature(game, defender);
        var secondBlocker = Creature(game, defender);

        await WatchedAttackCohortInAGameTests.Declare(game, attacker, (subject, defender), (secondAttacker, defender));
        if (head == WatchBlocker)
            game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(firstBlocker, 1));
        var blocks = head switch
        {
            WatchBlocker => new BlockPlan([new(firstBlocker, subject), new(firstBlocker, secondAttacker)]),
            WatchUnblocked => new BlockPlan([new(firstBlocker, secondAttacker)]),
            _ => new BlockPlan([new(firstBlocker, subject), new(secondBlocker, subject)]),
        };
        var request = new BlockRequest(defender, [subject, secondAttacker], [firstBlocker, secondBlocker]);
        Assert.Null(request.Check(blocks));
        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(request) { Declared = blocks, Checked = true }], game.Game.Combat!,
            game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, attacker);
        var check = watch();
        await game.ResolveAsync();
        check(head == WatchPair ? 2 : 1);
    }
}
