using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CoinFlipSpellGame : SpellRowGame
{
    internal const string Partition = "flip-coins";
    internal const string Extra = "flip a coin. If you win the flip, take an extra turn after this one";
    private const string Verdict = "flip a coin. If you win the flip, destroy all creatures with power 2 or less. If you lose the flip, destroy all creatures with power 3 or greater";
    private const string Sky = "flip a coin. If you win the flip, ~ deals 1 damage to each creature and each player. If you lose the flip, each player draws a card";

    internal override string Row => Partition;
    internal override IEnumerable<string> OtherWords =>
        [Extra.Replace("win", "lose", StringComparison.Ordinal), Extra.Replace("win the flip", "win that flip", StringComparison.Ordinal),
         Extra.Replace("you win", "they win", StringComparison.Ordinal)];

    private sealed record Run(List<CoinFlippedEvent> Flips, List<ExtraTurnAddedEvent> Added,
        (Player Seat, int Life, int Hand, Card Small, Card Big)[] Board, string Words, CoinFace Call);

    private static Run Prepare(TestGame game, Player you, string words, CoinFace call)
    {
        var board = game.Players.Select(player =>
        {
            game.Place(player, "Island", ZoneType.Library);
            return (player, player.LifeTotal, player.Zones.Hand.Count,
                game.Place(player, "Grizzly Bears"), game.Place(player, "Hill Giant"));
        }).ToArray();
        game.Script(you).QueueMode((int)call);
        return new(game.Record<CoinFlippedEvent>(), game.Record<ExtraTurnAddedEvent>(), board, words, call);
    }

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var game = scene.Game;
        var you = scene.You;
        var words = (string)scene.Facts["words"]!;
        var builder = CardDefinition.Instant((string?)scene.Facts["self"] ?? "Coin Fixture", "{R}");
        if (spell is not null) builder.Spell(_ => { }, spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "R");
        scene.Facts[Partition] = Prepare(game, you, words, CallForWin());
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
    }

    // TestGame's fixed default seed has no draws before the cast in this fixture.
    private static CoinFace CallForWin() => new Majik.Core.Random.GameRandom(1).FlipCoin() ? CoinFace.Heads : CoinFace.Tails;

    internal void Check(Scene scene) => Check((Run)scene.Facts[Partition]!, scene.Game, scene.You, mustWin: true);
    internal override void Check(Snapshot before, Snapshot after) => throw new NotSupportedException();

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => Play(name, variant, seats);

    internal async Task Play(string name, Variant variant, int seats = 2, bool countered = false, bool replaced = false)
    {
        async Task<bool> Resolve(CoinFace call)
        {
            using var game = Table.New(variant, atLeast: seats);
            var table = Table.Of(game);
            var you = table.You;
            var row = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(name)!;
            var words = PrintedLines.Of(row).Single(line => line.Text.StartsWith("Flip a coin", StringComparison.Ordinal)).Text;
            var caster = variant == Variant.Copy ? table.Owner : you;
            var card = game.Place(table.Owner, name, variant == Variant.ControlChange ? ZoneType.Exile : ZoneType.Hand);
            game.SetTurn(caster);
            game.AddMana(caster, "UURRRRCC");
            if (replaced) game.Place(table.Foe, ScenarioKit.GraveyardReplacement);

            var run = Prepare(game, you, Normalise(words, name), call);
            if (variant == Variant.ControlChange)
            {
                ExilePlayPermission.Grant(card, caster, PermittedCastPrice.ItsManaCost);
                var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(x => x.Card == card).Cost;
                Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost: way)));
            }
            else
                Assert.True(await game.CastAsync(caster, card), string.Join("; ", game.Script(caster).ActionsReversed));

            if (countered)
            {
                await ScenarioKit.Cast(game, table.Foe, "Counterspell", "UU", game.Services.Stack.Top!);
                await game.ResolveAsync();
                Assert.Empty(run.Flips);
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, caster);
                game.AddMana(caster, "UURRRRCC");
                Assert.True(await game.CastAsync(caster, card));
            }

            if (variant == Variant.Copy)
            {
                var original = game.Services.Stack.Top!;
                await ScenarioKit.Cast(game, you, ScenarioKit.SpellCopier, "RR", original);
                using (game.Game.EnterScope())
                {
                    await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
                    Assert.NotSame(original, game.Services.Stack.Top);
                    await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
                }
                Assert.Same(original, game.Services.Stack.Top);
            }
            else
                await game.ResolveAsync();

            if (replaced) Assert.Equal(ZoneType.Exile, card.Zone);
            return Check(run, game, you);
        }

        Assert.NotEqual(await Resolve(CoinFace.Heads), await Resolve(CoinFace.Tails));
    }

    private static string Normalise(string words, string name)
    {
        words = words.TrimEnd('.').Replace(name, "~", StringComparison.Ordinal);
        return char.ToLowerInvariant(words[0]) + words[1..];
    }

    private static bool Check(Run run, TestGame game, Player you, bool mustWin = false)
    {
        var flip = Assert.Single(run.Flips);
        Assert.Same(you, flip.Flipper);
        Assert.Equal(run.Call, flip.Call);
        var won = flip.Face == run.Call;
        Assert.Equal(won, flip.Won);
        if (mustWin) Assert.True(won);

        var (words, extra) = (run.Words, won ? 1 : 0);
        switch (words)
        {
            case Extra:
                Assert.Equal(extra, game.Services.ExtraTurns.Pending);
                Assert.Equal(extra, run.Added.Count);
                Assert.All(run.Added, added => Assert.Same(you, added.Player));
                break;
            case Verdict:
                foreach (var (_, _, _, small, big) in run.Board)
                {
                    Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, small.Zone);
                    Assert.Equal(won ? ZoneType.Battlefield : ZoneType.Graveyard, big.Zone);
                }
                break;
            case Sky:
                foreach (var (seat, life, hand, small, big) in run.Board)
                {
                    Assert.Equal(life - extra, seat.LifeTotal);
                    Assert.Equal(extra, ((Permanent)small).MarkedDamage);
                    Assert.Equal(extra, ((Permanent)big).MarkedDamage);
                    Assert.Equal(hand + (won ? 0 : 1) - (seat == you ? 1 : 0), seat.Zones.Hand.Count);
                }
                break;
            default:
                Assert.Fail("The printed outcome was changed.");
                break;
        }
        return won;
    }
}

[Trait("Category", "Guard")]
public sealed class CoinFlipSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = CoinFlipSpellGame.Partition;
    private static CoinFlipSpellGame Game => new();

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task TheWinningSpellSchedulesTheExtraTurn() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, "flip-coins;" + CoinFlipSpellGame.Extra));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task TheCasterOfAnOpponentsSpellCalls() => Game.PlayCard("Puppet's Verdict", Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task WinterSkyReachesAllThreeSeats() => Game.PlayCard("Winter Sky", Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task TheControllerOfACopyCallsWithoutTheOriginalCaster() =>
        Game.PlayCard("Puppet's Verdict", Variant.Copy, seats: 3);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task CounteringBeforeTheFirstCastResolvesLeavesOnlyTheSecondCall() =>
        Game.Play("Puppet's Verdict", Variant.Plain, countered: true);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task TheSpellStillFlipsWhenExiledOnResolution() =>
        Game.Play("Winter Sky", Variant.Plain, replaced: true);
}
