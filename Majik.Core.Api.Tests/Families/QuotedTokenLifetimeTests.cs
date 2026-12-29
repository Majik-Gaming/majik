using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(SacrificeForManaFamily.FamilyName)]
public sealed class QuotedTokenLifetimeTests(ITestOutputHelper output)
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    // This slice plays the mana line on a created bearer. Standalone cards have independent release proofs.
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(_ => throw new InvalidOperationException("Standalone sacrifice mana has no whole-card proof yet."), canPlay: _ => false);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task SpawnBindOnceAndSettledAbilityReadsAllocateNothing(int count)
    {
        using var game = new TestGame();
        var syntax = new LineReading("sacrifice-for-mana", "C", "this token");
        var quote = new QuotedAbilityDef(
            Seq.Of<AbilityDef>(new TapManaDef(Seq.Of("{C}"), SacrificeSelf: true, Tap: false)), TokenQuoteJoin.With, syntax);
        var effect = new EffectDef.CreateCreatureTokens(QuantityDef.Of(count), 0, 1, default(Seq<ValueObjects.ManaColor>),
            Seq.Of(CardSubtype.Eldrazi, CardSubtype.Spawn), default) { Abilities = Seq.Of<FrameDef>(quote) };
        var you = game.Alice;
        await TokenFactory.CreateOnBattlefieldAsync(effect.TokenSpec(), you, count,
            ResolutionContext.For(you, game.Script(you), game.Context(you), chosenTargets: null));
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(count, tokens.Length);
        var original = tokens.Select(token => Assert.Single(token.Abilities)).ToArray();
        Assert.Equal(count, original.Distinct().Count());
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var identities = 0;

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            identities = 0;
            for (var pass = 0; pass < 100; pass++)
                for (var index = 0; index < tokens.Length; index++)
                    if (ReferenceEquals(original[index], tokens[index].EffectiveAbilities[0])) identities++;
        }).AtMost(0);

        Assert.Equal(100 * count, identities);
        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        output.WriteLine($"{count} tokens, {original.Length} ability instances, {identities} settled ability reads, {bytes} allocated bytes.");
    }

    [Fact]
    public async Task ASpawnsSacrificeInAForkSpendsOnlyTheForkedObject()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Enter(game.Alice, "Dread Drone");
        await game.ResolveAsync();
        var spawn = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.IsToken);
        spawn.Tap();

        var fork = SandboxGame.From(game.Players, new GameRandom(12), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var player = fork.State.PlayerFor(game.Alice);
        using var scope = fork.Driver.Open();
        var copy = Assert.Single(player.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card.IsTapped);
        var ability = Assert.Single(copy.EffectiveAbilities.OfType<ManaAbility>());
        Assert.Equal("{C}", ability.Activate().ToBraceString());
        Assert.False(copy.IsPresentOnBattlefield);
        Assert.True(spawn.IsPresentOnBattlefield);
    }
}
