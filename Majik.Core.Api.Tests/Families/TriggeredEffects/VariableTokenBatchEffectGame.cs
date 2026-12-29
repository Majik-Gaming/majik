using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 107.3m, 111.3, 608.2h. Use the spell's X for its own entry or count the named objects at resolution.</summary>
internal sealed class VariableTokenBatchEffectGame : TriggeredEffectGame
{
    internal const int FixtureX = 3;
    private const string Start = "create X ";
    private const string Where = ", where X is ";

    internal override string Id => "variable-token-batch";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "create X 1/1 red Officer creature tokens, where X is the number of differently named lands you control");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (trigger is "When ~ dies" or "When ~ is put into a graveyard from the battlefield"
            && DeathTokenBatchEffectGame.ReadBatch(effect) is not null) return null;
        if (ReadBatch(effect) is not { } batch || batch.Amount is null && trigger != "When ~ enters") return null;
        return new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, VariableTokenBatch = batch };
    }

    private static VariableTriggerTokenBatch? ReadBatch(string effect)
    {
        if (!effect.StartsWith(Start, StringComparison.Ordinal)) return null;
        var where = effect.IndexOf(Where, StringComparison.Ordinal);
        var amount = where < 0 ? null : CountedWords.Of("draw cards equal to " + effect[(where + Where.Length)..], readsTokenCounts: true);
        if (where >= 0 && amount is null) return null;
        var body = effect[Start.Length..(where < 0 ? effect.Length : where)];
        const string tapped = "tapped ";
        var entersTapped = body.StartsWith(tapped, StringComparison.Ordinal);
        if (entersTapped) body = body[tapped.Length..];
        if (QuotedTokenEvidence.Read("create two " + body) is { } quote)
            return new(amount, quote.Token, null, entersTapped) { Quote = quote };
        if (TriggeredCreatureToken.Read("create two " + body) is { } creatureToken)
            return new(amount, creatureToken, null, entersTapped);
        const string plural = " tokens";
        return body.EndsWith(plural, StringComparison.Ordinal)
            && PredefinedToken.All.Any(token => !token.IsAura && token.Name == body[..^plural.Length])
            ? new(amount, null, body[..^plural.Length] + " Token", entersTapped) : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        words.VariableTokenBatch!.Amount?.Arrange(game);

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.VariableTokenBatch!.Before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var batch = words.VariableTokenBatch!;
        var created = DeathTokenBatchEffectGame.Tokens(game).Where(permanent => !batch.Before.Contains(permanent)).ToHashSet();
        var count = batch.Amount?.Count(game, you, named.FirstOrDefault(), excluded: created) ?? words.EntryTokenX;
        var expected = count * firings * (words.Doubler == you ? 2 : 1);
        if (batch.Quote is { } quote) quote.Check(you, created.ToArray(), expected);
        else if (batch.Creature is { } token) token.Compare(you, created, expected);
        else
        {
            Assert.Equal(expected, created.Count);
            Assert.All(created, permanent =>
            {
                Assert.Equal(batch.Predefined, permanent.Name);
                Assert.Same(you, permanent.Controller);
                Assert.Same(you, permanent.Owner);
            });
        }
        var replacementTaps = game.Players.Any(player => player != you
            && player.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        Assert.All(created, permanent => Assert.Equal(batch.Tapped || replacementTaps
            && (permanent.HasType(CardType.Creature) || permanent.HasType(CardType.Land)), permanent.IsTapped));
    }

    internal static async Task<Permanent> CastSource(TestGame game, Player caster, Card source, int x)
    {
        var cost = source.ManaCost ?? "";
        var mana = new string('C', x * ManaCost.Parse(cost).XSymbols)
            + SpellLines.Mana(cost).Replace("X", "", StringComparison.Ordinal);
        game.SetTurn(caster);
        game.Place(caster, source, ZoneType.Hand);
        await ScenarioKit.CastForX(game, caster, source, x, mana);
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
        return Assert.IsAssignableFrom<Permanent>(source);
    }

    internal static Task PlayEntryFixture(TestGame game, Player caster, TriggeredWords words,
        TriggeredAbilityDef? frame, bool sourceLeaves)
    {
        var fixture = CardDefinition.Creature("Cast Entry Fixture", "{X}{W}", 3, 8);
        if (frame is not null) fixture.WithAbility(frame);
        var source = (Card)DefinitionBuild.Build(fixture.Build(), caster);
        return TriggeredLineGames.Play(game, caster, game.Bob, words with { EntryTokenX = FixtureX }, null, null,
            sourceLeaves, castEntry: () => CastSource(game, caster, source, FixtureX));
    }
}

internal sealed record VariableTriggerTokenBatch(CountedWords? Amount, TriggeredCreatureToken? Creature, string? Predefined, bool Tapped)
{
    internal HashSet<Permanent> Before { get; set; } = [];
    internal QuotedTokenEvidence? Quote { get; init; }
}

internal sealed partial record TriggeredWords
{
    internal VariableTriggerTokenBatch? VariableTokenBatch { get; init; }
    internal int EntryTokenX { get; init; }
}
