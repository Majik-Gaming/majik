using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>What a bot sends when a watcher rewards or taxes the declaration, in whole games at two and four seats.</summary>
public sealed class DeclaredGroupAttackChoiceTests
{
    private const string Exaltation = "Angelic Exaltation";
    private const string Orim = "Orim's Prayer";
    private const string Everett = "Everett K. Ross, Hapless Attaché";

    private sealed record Body(int Power, int Toughness, params string[] Keywords);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDamagePastAChumpBlockWinsBeforeALoneBonus(bool desktop)
    {
        var (sent, lost) = await Attacks(desktop, Exaltation, null, 20, 10,
            [new(10, 10, "Trample"), new(2, 2, "Flying")], [new(1, 1)]);
        Assert.Equal(2, sent);
        Assert.True(lost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastPoisonCountersWinBeforeALoneBonus(bool desktop)
    {
        var (_, lost) = await Attacks(desktop, Exaltation, null, 20, 20,
            [new(2, 2, "Flying", "Infect"), new(3, 3, "Flying"), new(3, 3)], [new(4, 4)],
            game => game.Bob.PoisonCounters = 8);
        Assert.True(lost);
    }

    [Theory]
    [InlineData(false, Orim)]
    [InlineData(false, Everett)]
    [InlineData(true, Orim)]
    [InlineData(true, Everett)]
    public async Task SmallBlockersDoNotKeepAMuchLargerArmyHome(bool desktop, string watcher)
    {
        var (sent, _) = await Attacks(desktop, null, watcher, 20, 20,
            [new(5, 5), new(5, 5), new(5, 5)], [new(1, 1), new(1, 1), new(1, 1)]);
        Assert.Equal(3, sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackThatOnlyFeedsThePrayerStaysHome(bool desktop)
    {
        var (sent, _) = await Attacks(desktop, null, Orim, 20, 20,
            [new(3, 3), new(3, 3), new(3, 3)], [new(0, 4), new(0, 4), new(0, 4)]);
        Assert.Equal(0, sent);
    }

    [Theory]
    [InlineData(false, null, 0)]
    [InlineData(false, "Rafiq of the Many", 1)]
    [InlineData(false, Exaltation, 1)]
    [InlineData(true, null, 0)]
    [InlineData(true, "Rafiq of the Many", 1)]
    [InlineData(true, Exaltation, 1)]
    public async Task ACreatureThatWinsItsFightOnlyWithTheBonusAttacksAlone(bool desktop, string? watcher, int expected)
    {
        var (sent, _) = await Attacks(desktop, watcher, null, 20, 20,
            [new(3, 3), new(3, 3), new(3, 3)], [new(4, 4), new(4, 4), new(4, 4)]);
        Assert.Equal(expected, sent);
    }

    [Theory]
    [InlineData(false, 2, 0)]
    [InlineData(false, 3, 2)]
    [InlineData(true, 2, 0)]
    [InlineData(true, 3, 2)]
    public async Task TheOathDoesNotTakeTheBotsLastLife(bool desktop, int life, int expected)
    {
        var (sent, _) = await Attacks(desktop, null, "Oath of Kaya", life, 20, [new(3, 3), new(3, 3)], [], game =>
        {
            game.Place(game.Bob, (Permanent)DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 3).Build(), game.Bob));
            Forbid(game, game.Bob);
        }, seats: [2]);
        Assert.Equal(expected, sent);
    }

    private static async Task<(int Sent, bool BobLost)> Attacks(bool desktop, string? mine, string? theirs, int life, int bobLife,
        Body[] attackers, Body[] blockers, Action<TestGame>? arrange = null, int[]? seats = null)
    {
        (int Sent, bool Lost)? answer = null;
        foreach (var count in seats ?? [2, 4])
        {
            var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
            using var game = new TestGame(seat, seat, count == 4 ? seat : null, dave: count == 4 ? seat : null, seed: 7565);
            var you = game.Alice;
            if (mine is not null && game.Place(you, mine) is Permanent own && own.IsEffectivelyCreature())
                using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(own, "Defender");
            if (theirs is not null && game.Place(game.Bob, theirs) is Permanent watcher && watcher.IsEffectivelyCreature()) watcher.Tap();
            foreach (var body in attackers) Place(game, you, body).ClearSummoningSickness();
            foreach (var body in blockers) Place(game, game.Bob, body);
            you.LoseLife(20 - life);
            game.Bob.LoseLife(20 - bobLife);
            arrange?.Invoke(game);
            foreach (var other in game.Players.Skip(2)) Forbid(game, other);
            game.SetAgent(game.Bob, new HeuristicBotAgent());
            game.SetAgent(you, desktop
                ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
                : new HeuristicBotAgent());
            var attacks = game.Record<CreatureAttacksEvent>();

            await game.RunTurnAsync(you);

            Assert.False(you.HasLost);
            // A won game may be won with one attacker more or less, so only the win is compared then.
            var result = (attacks.Count, game.Bob.HasLost);
            if (answer is not { } first) answer = result;
            else if (first.Lost) Assert.True(game.Bob.HasLost);
            else Assert.Equal(first, result);
        }
        return answer!.Value;
    }

    private static Permanent Place(TestGame game, Majik.Core.Players.Player owner, Body body)
    {
        var card = CardDefinition.Creature("Fixture Body", "", body.Power, body.Toughness);
        foreach (var keyword in body.Keywords) card = card.WithKeyword(keyword);
        return (Permanent)game.Place(owner, DefinitionBuild.Build(card.Build(), owner));
    }

    private static void Forbid(TestGame game, Majik.Core.Players.Player defender) =>
        game.Services.Effects.Register(RuleEffects.ForbidsAttackFor(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            null, defender, AttackedKinds.Player, DurationDef.UntilYourNextTurn));
}
