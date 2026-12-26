using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetPlayerTokenScaleTests(ITestOutputHelper output)
{
    [Fact]
    public async Task TheQuantityReadsTheCasterBeforeCreationUsesTheTarget()
    {
        var effect = new EffectDef.CreatePredefinedTokens(new QuantityDef.HandSize(), PredefinedToken.Gold)
        {
            Creator = new Affected.Target(0),
        };
        var definition = CardDefinition.Instant("Counted batch fixture", "{U}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.Player()), effect)).Build();
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "U");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.Zones.Hand.Count.Should().Be(0);
        game.Bob.Zones.Battlefield.CardsView.Should().HaveCount(2)
            .And.OnlyContain(card => card.Name == PredefinedToken.Gold.TokenName && card.Owner == game.Bob);
    }

    [Theory]
    [InlineData("a Treasure token", 1)]
    [InlineData("ten Treasure tokens", 10)]
    public async Task OneHundredResolutionsWithCompetingReplacements(string batch, int count)
    {
        var line = "Target player creates " + batch;
        var host = new CardEntity { Name = "Token batch fixture", TypeLine = "Instant", OracleText = line + "." };
        var read = OneLineSpell.Read(line, host);
        Assert.NotNull(read);
        var definition = CardDefinition.Instant(host.Name, "{U}").WithSpell(read.Value.Spell).Build();

        for (var seed = 0; seed < 100; seed++)
        {
            using var game = new TestGame(seed: seed);
            game.SetTurn(game.Alice);
            game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Bob));
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (intent, _) => intent.Controller == game.Bob, (intent, _) => intent with { Count = intent.Count + 1 }, tag: "Add one token"));
            game.Script(game.Bob).QueueReplacementOrder(seed % 2);
            var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
            game.AddMana(game.Alice, "U");
            (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
            await game.ResolveAsync();

            game.Alice.Zones.Battlefield.CardsView.Should().BeEmpty();
            game.Bob.Zones.Battlefield.CardsView.Should().HaveCount(count * 2 + (seed % 2 == 0 ? 2 : 1))
                .And.OnlyContain(card => card.Name == PredefinedToken.Treasure.TokenName && card.Owner == game.Bob);
        }
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public async Task UnchangedControllerBatchMeasurement()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_TARGET_TOKEN_MEASURE") != "1") return;
        for (var seed = 0; seed < 5; seed++) await Play(seed);

        using var process = Process.GetCurrentProcess();
        var beforeCpu = process.TotalProcessorTime;
        var beforeBytes = GC.GetTotalAllocatedBytes(precise: true);
        var games = new string[10];
        for (var seed = 0; seed < games.Length; seed++) games[seed] = await Play(seed);
        var cpu = process.TotalProcessorTime - beforeCpu;
        var bytes = GC.GetTotalAllocatedBytes(precise: true) - beforeBytes;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', games))));
        output.WriteLine(FormattableString.Invariant(
            $"Controller Gold: {cpu.TotalMilliseconds / games.Length:F2} CPU ms/game, {bytes / games.Length} bytes/game, {fingerprint}"));

        static async Task<string> Play(int seed)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var game = new TestGame(seed: seed);
            game.SetTurn(game.Alice);
            var bear = game.Place(game.Bob, "Grizzly Bears");
            await ScenarioKit.Cast(game, game.Alice, "Gild", "3B", bear);
            await game.ResolveAsync();
            bear.Zone.Should().Be(ZoneType.Exile);
            game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle().Which.Name.Should().Be("Gold Token");
            return StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        }
    }
}
