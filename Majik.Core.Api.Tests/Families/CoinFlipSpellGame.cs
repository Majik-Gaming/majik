using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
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
using Majik.Core.Random;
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
    private const string Boost = "flip a coin. If you win the flip, target creature gets +1/+1 until end of turn";

    internal override string Row => Partition;
    internal override IEnumerable<string> OtherWords =>
        [Extra.Replace("win", "lose", StringComparison.Ordinal), Extra.Replace("win the flip", "win that flip", StringComparison.Ordinal),
         Extra.Replace("you win", "they win", StringComparison.Ordinal)];

    private sealed record SeatBoard(Player Seat, int Life, int Hand, Permanent Small, Permanent Big, Card Fragile, Permanent Artifact);
    private sealed record Run(List<CoinFlippedEvent> Flips, List<ExtraTurnAddedEvent> Added, SeatBoard[] Board, CoinFace Call);

    private static Run Prepare(TestGame game, Player you, CoinFace call)
    {
        var board = game.Players.Select(player =>
        {
            game.Place(player, "Island", ZoneType.Library);
            return new SeatBoard(player, player.LifeTotal, player.Zones.Hand.Count,
                (Permanent)game.Place(player, "Grizzly Bears"), (Permanent)game.Place(player, "Hill Giant"),
                game.Place(player, "Llanowar Elves"), (Permanent)game.Place(player, "Sol Ring"));
        }).ToArray();
        game.Script(you).QueueMode((int)call);
        return new(game.Record<CoinFlippedEvent>(), game.Record<ExtraTurnAddedEvent>(), board, call);
    }

    internal override async Task PlaySpell(SpellDef? spell, Scene scene) =>
        scene.Facts[Partition] = await PlayFixture(scene.Game, scene.You, spell, CallForWin(),
            (string?)scene.Facts["self"] ?? "Coin Fixture");

    private static async Task<Run> PlayFixture(TestGame game, Player you, SpellDef? spell, CoinFace call,
        string name, bool targetLeaves = false)
    {
        var builder = CardDefinition.Instant(name, "{R}");
        if (spell is not null) builder.WithSpell(spell);
        var card = game.Place(you, DefinitionBuild.Build(builder.Build(), you), ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "R");
        var run = Prepare(game, you, call);
        if (spell is { Targets.Count: > 0 })
        {
            var target = run.Board.Last(row => row.Seat != you).Small;
            Assert.True(await game.CastAsync(you, card, target), string.Join(", ", game.Script(you).ActionsReversed));
            var cast = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
            Assert.Same(target, Assert.Single(cast.ChosenTargets)); // CR 601.2c
            Assert.Empty(run.Flips);
            Assert.Equal(2, target.GetEffectivePower());
            Assert.Equal(2, target.GetEffectiveToughness());
            if (targetLeaves) game.Leave(target, ZoneType.Exile);
        }
        else Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
        return run;
    }

    // TestGame's fixed default seed has no draws before the cast in this fixture.
    private static CoinFace CallForWin() => new GameRandom(1).FlipCoin() ? CoinFace.Heads : CoinFace.Tails;

    internal static async Task PlayTargetedLine(string cardName, bool win, bool targetLeaves)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(cardName)!;
        var family = new InstructionSpellFamily();
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Text.StartsWith("Flip a coin", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.Single(spell.Targets);
        using var game = new TestGame(seed: 1);
        var winningCall = CallForWin();
        var call = win ? winningCall : winningCall == CoinFace.Heads ? CoinFace.Tails : CoinFace.Heads;
        var random = new GameRandom(1);
        using (game.Game.EnterScope()) GameRandomRegistry.Set(game.Alice, random);
        var run = await PlayFixture(game, game.Alice, spell, call, "Coin Fixture", targetLeaves);
        if (targetLeaves)
        {
            // CR 608.2b: the only target is illegal, so no coin is called or sampled.
            Assert.Empty(run.Flips);
            Assert.False(random.HasDrawn);
            Assert.All(run.Board, row => Assert.Equal(3, row.Big.GetEffectivePower()));
        }
        else Assert.Equal(win, Check(run, game, game.Alice, Boost));
    }

    internal void Check(Scene scene, string words) =>
        Check((Run)scene.Facts[Partition]!, scene.Game, scene.You,
            Normalise(words, (string?)scene.Facts["self"] ?? "Coin Fixture"), mustWin: true);
    internal override void Check(Snapshot before, Snapshot after) => throw new NotSupportedException();

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => Play(name, variant, seats);

    internal async Task Play(string name, Variant variant, int seats = 2, bool countered = false, bool replaced = false)
    {
        async Task<bool> Resolve(CoinFace call)
        {
            using var game = Table.New(variant, atLeast: seats);
            var table = Table.Of(game);
            var you = table.You;
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var words = PrintedLines.Of(row).Single(line => line.Text.StartsWith("Flip a coin", StringComparison.Ordinal)).Text;
            var caster = variant == Variant.Copy ? table.Owner : you;
            var card = game.Place(table.Owner, name, variant == Variant.ControlChange ? ZoneType.Exile : ZoneType.Hand);
            game.SetTurn(caster);
            game.AddMana(caster, "UURRRRCC");
            if (replaced) game.Place(table.Foe, ScenarioKit.GraveyardReplacement);

            var run = Prepare(game, you, call);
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
            return Check(run, game, you, Normalise(words, name), replaced: replaced);
        }

        Assert.NotEqual(await Resolve(CoinFace.Heads), await Resolve(CoinFace.Tails));
    }

    private static string Normalise(string words, string name)
    {
        words = words.TrimEnd('.').Replace(name, "~", StringComparison.Ordinal);
        return char.ToLowerInvariant(words[0]) + words[1..];
    }

    private static bool Check(Run run, TestGame game, Player you, string words, bool mustWin = false, bool replaced = false)
    {
        var flip = Assert.Single(run.Flips);
        Assert.Same(you, flip.Flipper);
        Assert.Equal(run.Call, flip.Call);
        var won = flip.Face == run.Call;
        Assert.Equal(won, flip.Won);
        if (mustWin) Assert.True(won);

        var extra = won ? 1 : 0;
        switch (words)
        {
            case Extra:
                Assert.Equal(extra, game.Services.ExtraTurns.Pending);
                Assert.Equal(extra, run.Added.Count);
                Assert.All(run.Added, added => Assert.Same(you, added.Player));
                break;
            case Verdict:
                foreach (var (_, _, _, small, big, fragile, artifact) in run.Board)
                {
                    Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, small.Zone);
                    Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, fragile.Zone);
                    Assert.Equal(won ? ZoneType.Battlefield : ZoneType.Graveyard, big.Zone);
                    Assert.Equal(ZoneType.Battlefield, artifact.Zone);
                }
                break;
            case Sky:
                foreach (var (seat, life, hand, small, big, fragile, artifact) in run.Board)
                {
                    Assert.Equal(life - extra, seat.LifeTotal);
                    Assert.Equal(extra, small.MarkedDamage);
                    Assert.Equal(extra, big.MarkedDamage);
                    Assert.Equal(won ? (replaced ? ZoneType.Exile : ZoneType.Graveyard) : ZoneType.Battlefield, fragile.Zone);
                    Assert.Equal(0, artifact.MarkedDamage);
                    Assert.Equal(hand + (won ? 0 : 1) - (seat == you ? 1 : 0), seat.Zones.Hand.Count);
                }
                break;
            case Boost:
                var target = run.Board.Last(row => row.Seat != you).Small;
                foreach (var (_, _, _, small, big, _, _) in run.Board)
                {
                    var boost = small == target ? extra : 0;
                    Assert.Equal((2 + boost, 2 + boost), (small.GetEffectivePower(), small.GetEffectiveToughness()));
                    Assert.Equal((3, 3), (big.GetEffectivePower(), big.GetEffectiveToughness()));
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

    [Theory]
    [InlineData("Aleatory", true, false)]
    [InlineData("Chaotic Strike", false, false)]
    [InlineData("Chaotic Strike", true, true)]
    public Task TheBranchUsesTheTargetDeclaredBeforeTheCall(string card, bool win, bool targetLeaves) =>
        CoinFlipSpellGame.PlayTargetedLine(card, win, targetLeaves);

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
