using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(TokensTogetherSpellFamily.FamilyName)]
[Trait("NotAGuard", "plays each spell's token creation")]
public sealed class TokensTogetherSpellInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TokensTogetherSpellFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(Play);

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && NamedCardFactory.DefinitionOf(card.Name)?.Faces
            .Any(face => face.Spell == ((SpellLineFamily)Family).DefineSpell(reading)) == true;

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachSpellCreatesOneBatch(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var seating = Table.SeatAtLeast(seats);
            await Play(name);
        }
    }

    private static async Task Play(string name)
    {
        using var game = Table.New();
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printing = Assert.Single(Family.LinesOf(name));
        var face = FaceCast.Printing(card, PrintedLines.Of(card).Single(line => line.Number == printing.Line));
        var spell = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, SpellLines.Mana(face.ManaCost));
        Assert.True(await game.ActAsync(game.Alice, face.Cast(spell)));
        await game.ResolveAsync();
        var expected = Assert.IsType<EffectDef.CreateTokensTogether>(((SpellLineFamily)Family).DefineSpell(printing.Reading)!.Effect);
        TokenCreationChecks.Check(game.Alice, moves, expected, 1, 1);
    }
}

internal static class TokenCreationChecks
{
    internal static void Check(Player creator, IReadOnlyList<CardMovedEvent> moves, EffectDef.CreateTokensTogether expected,
        int firings, int multiplier, int announcedX = 0)
    {
        var parts = expected.Parts.Select(part => part switch
        {
            EffectDef.CreateCreatureTokens creature => (creature.TokenSpec(), Amount(creature.Count, announcedX), creature.EntersTapped),
            EffectDef.CreatePredefinedTokens predefined => (TokenFactory.PredefinedSpec(predefined.Token), Amount(predefined.Count, announcedX), predefined.Tapped),
            _ => throw new InvalidOperationException("Expected token characteristics."),
        }).ToArray();
        var names = parts.Select(part => part.Item1.Name).ToHashSet(StringComparer.Ordinal);
        var batches = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }
                && names.Contains(move.ArrivedCard.Name))
            .GroupBy(move => move.Simultaneous).ToArray();
        Assert.Equal(parts.Any(part => part.Item2 > 0) ? firings : 0, batches.Length);
        foreach (var batch in batches)
        {
            Assert.NotNull(batch.Key);
            var tokens = batch.Select(move => Assert.IsAssignableFrom<Permanent>(move.ArrivedCard)).ToArray();
            var position = 0;
            foreach (var (spec, count, tapped) in parts)
            {
                var group = tokens.Skip(position).Take(count * multiplier).ToArray();
                Assert.Equal(count * multiplier, group.Length);
                foreach (var token in group)
                {
                    Assert.Equal(spec.Name, token.Name);
                    Assert.Same(creator, token.Owner);
                    Assert.Same(creator, token.Controller);
                    if (tapped) Assert.True(token.IsTapped);
                    Assert.Equal(spec.IsCreature, token.HasType(CardType.Creature));
                    Assert.All(spec.ExtraTypes ?? [], type => Assert.True(token.HasType(type)));
                    if (spec.Predefined is { } predefined) Assert.True(token.HasType(predefined.Type));
                    Assert.All(spec.Keywords ?? [], keyword => Assert.True(token.HasEffectiveKeyword(keyword), keyword));
                    if (spec.IsCreature)
                    {
                        var printed = Assert.IsAssignableFrom<TokenFactory.TokenSpec>(token.TokenDefinition);
                        Assert.Equal((spec.Colors ?? []).Order(), CardColors.GetColors(token).Order());
                        Assert.Equal((spec.ExtraTypes ?? []).Order(), (printed.ExtraTypes ?? []).Order());
                        Assert.Equal((spec.Keywords ?? []).Order(StringComparer.Ordinal),
                            (printed.Keywords ?? []).Order(StringComparer.Ordinal));
                        Assert.Equal(spec.Power, token.GetEffectivePower());
                        Assert.Equal(spec.Toughness, token.GetEffectiveToughness());
                    }
                }
                position += group.Length;
            }
            Assert.Equal(position, tokens.Length);
        }
    }

    private static int Amount(QuantityDef count, int announcedX) =>
        count is QuantityDef.X ? announcedX : Assert.IsType<QuantityDef.Fixed>(count).Value;
}
