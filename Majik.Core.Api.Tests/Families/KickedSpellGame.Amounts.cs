using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using PrintedCohort = Majik.Core.Api.Tests.Families.FixedCreatureTokenSpellInAGameTests.PrintedCohort;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    // Expectations from the printed paragraphs, independent of the definition and its instruction readers.
    private enum Action { Any, Creature, Flying, Ground, All, Pump, Team, Copy, Tokens }
    private sealed record Amount(Action Kind, int Plain, int Kicked, int? PlainToughness = null,
        int? KickedToughness = null, params string[] Grants)
    {
        internal PrintedCohort? Tokens { get; init; }
    }

    private static Amount? AmountOf(string words)
    {
        if (!words.Contains(" instead", StringComparison.Ordinal)) return null;
        var first = words[..words.IndexOf(". If ", StringComparison.Ordinal)];
        if (first.StartsWith("~ deals ", StringComparison.Ordinal)
            && Regex.Matches(words, @"\d+(?= damage)") is [var baseDamage, var kickedDamage])
        {
            var kind = first.Split(" damage to ")[^1] switch
            {
                "any target" => Action.Any,
                "target creature" => Action.Creature,
                "each creature" => Action.All,
                "each creature with flying and each player" => Action.Flying,
                "each creature without flying and each player" => Action.Ground,
                _ => throw new InvalidOperationException($"No damage board for {words}."),
            };
            return new(kind, Number(baseDamage.Value), Number(kickedDamage.Value));
        }

        // A +1/+1 counter is not a change until end of turn.
        var single = first.StartsWith("target creature gets ", StringComparison.Ordinal);
        if ((single || first.StartsWith("creatures you control get ", StringComparison.Ordinal))
            && Regex.Matches(words, @"([+-]\d+)/([+-]\d+)") is [var plain, var kicked])
        {
            var grants = Regex.Match(words, @" and gains? (.+?) until end of turn").Groups[1].Value;
            var keywords = grants.Split(" and ", StringSplitOptions.RemoveEmptyEntries)
                .Select(k => char.ToUpperInvariant(k[0]) + k[1..]).ToArray();
            var kind = single ? Action.Pump : Action.Team;
            return new(kind, Number(plain.Groups[1].Value), Number(kicked.Groups[1].Value),
                Number(plain.Groups[2].Value), Number(kicked.Groups[2].Value), keywords);
        }

        if (words.Split(' ') is ["create", var from, .., "create", var to, "of", "those", "tokens", "instead"])
        {
            if (first.Contains("a copy of", StringComparison.Ordinal)) return new(Action.Copy, Count(from), Count(to));
            var tokens = PrintedCohort.Read("C" + first[1..] + ".");
            return new(Action.Tokens, tokens.Count, Count(to)) { Tokens = tokens };
        }
        return null;

        static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
        static int Count(string word) => word == "a" ? 1 : Array.IndexOf(KeywordActionLineFamily.Words, word);
    }

    private static async Task CastAmount(TestGame game, Table table, Card spell, Amount amount, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine)
    {
        var name = spell.Name;
        var copying = table.Variant == Variant.Copy;
        var caster = copying ? table.Owner : table.You;
        var foe = game.Players.First(player => player != caster);
        var wall = (Permanent)game.Place(foe, "Wall of Stone");
        // It outlives a kicked spell that shrinks it and that spell's copy (CR 704.5f), so its size shows what each of them took.
        var grown = amount is { Kind: Action.Pump, KickedToughness: < 0 } ? 6 : 0;
        if (grown > 0) wall.Counters.Add(CounterType.PlusOnePlusOne, grown);
        var flyer = (Permanent)game.Place(caster, "Shivan Dragon");
        var bears = (Permanent)game.Place(caster, Bears);
        if (scene is null && EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Contains("Lesson", StringComparison.Ordinal))
            Assert.True(spell.HasSubtype(CardSubtype.Lesson));
        var targeted = amount.Kind is Action.Any or Action.Creature or Action.Pump or Action.Copy;
        var hits = game.Record<DamageDealtEvent>();
        // Without its sole instruction the fixture has no spell to cast. Check the same board unchanged.
        if (omitLine)
        {
            Verify(scene, CheckResult);
            return;
        }

        ICard? offeredSacrifice = null;
        async Task Cast(bool kick)
        {
            offeredSacrifice = Pay(game, caster, spell, kick);
            if (targeted) game.Script(caster).QueueTargets([wall]);
            (await CastIt(game, caster, table.Owner, spell, kick)).Should().BeTrue($"{name}, kicked {kick}");
            caster.ManaPool.IsEmpty.Should().BeTrue();
        }

        if (countered)
        {
            await Cast(true);
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
            await game.ResolveAsync();
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
        }
        await Cast(kicked);
        var requests = game.Script(caster).TargetRequestsSeen;
        requests.Should().HaveCount(targeted ? countered ? 2 : 1 : 0);
        if (targeted)
        {
            object[] legal = amount.Kind == Action.Any ? [wall, bears, flyer, .. game.Players] : [wall, bears, flyer];
            if (offeredSacrifice is not null) legal = [.. legal, offeredSacrifice];
            requests[^1].LegalCandidates.Should().BeEquivalentTo(legal);
        }

        if (copying)
        {
            var copy = game.Place(table.You, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(table.You, "RR");
            game.Script(table.You).QueueTargets([game.Services.Stack.GetAll().Single()]);
            if (targeted) game.Script(table.You).QueueTargets([]);
            (await game.CastAsync(table.You, copy)).Should().BeTrue();
        }
        if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
        await game.ResolveAsync();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        Verify(scene, CheckResult);

        void CheckResult()
        {
            var n = kicked ? amount.Kicked : amount.Plain;
            var times = copying ? 2 : 1;
            switch (amount.Kind)
            {
                case Action.Pump:
                case Action.Team:
                    var toughnessChange = (kicked ? amount.KickedToughness : amount.PlainToughness) ?? n;
                    void Check(Permanent creature, int power, int toughness, int changes)
                    {
                        creature.GetEffectivePower().Should().Be(power + n * changes);
                        creature.GetEffectiveToughness().Should().Be(toughness + toughnessChange * changes);
                        foreach (var keyword in amount.Grants)
                            creature.HasEffectiveKeyword(keyword).Should().Be(kicked && changes != 0);
                    }
                    Check(wall, grown, 8 + grown, amount.Kind == Action.Pump ? times : times - 1);
                    Check(bears, 2, 2, amount.Kind == Action.Team ? 1 : 0);
                    Check(flyer, 5, 5, amount.Kind == Action.Team ? 1 : 0);
                    game.Services.Effects.ExpireEndOfTurn();
                    Check(wall, grown, 8 + grown, 0);
                    Check(bears, 2, 2, 0);
                    Check(flyer, 5, 5, 0);
                    break;
                case Action.Copy:
                case Action.Tokens:
                    foreach (var player in game.Players)
                    {
                        var tokens = player.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken).ToList();
                        var count = player == caster || copying && player == table.You ? n : 0;
                        if (amount.Tokens is { } printed)
                        {
                            printed.Compare(player, tokens, count);
                            continue;
                        }
                        tokens.Should().HaveCount(count);
                        foreach (var token in tokens)
                        {
                            Assert.Same(player, token.Controller);
                            Assert.Equal(wall.Name, token.Name);
                            Assert.Equal((0, 8), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                            Assert.True(token.HasEffectiveKeyword("Defender"));
                        }
                    }
                    break;
                default:
                    object[] recipients = amount.Kind switch
                    {
                        Action.Flying => [flyer, .. game.Players],
                        Action.Ground => [wall, bears, .. game.Players],
                        Action.All => [wall, bears, flyer],
                        _ => [wall],
                    };
                    // If a copy killed a recipient the original cannot hit it again (CR 704.5g).
                    hits.Should().OnlyContain(hit => hit.Amount == n && hit.SourceCard!.Name == name);
                    var expected = copying ? recipients.Concat(recipients.Where(r => r != bears || n < 2)) : recipients;
                    hits.Select(h => (object?)h.TargetCard ?? h.TargetPlayer).Should().BeEquivalentTo(expected);
                    break;
            }
        }
    }
}
