using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    private const string ExtraSentence = ". If this spell was kicked, ";

    private static bool HasReferenceBoard(string words) =>
        words.StartsWith("target player discards ", StringComparison.Ordinal)
        || words.Contains("those creatures also gain ", StringComparison.Ordinal)
        || words.Contains("they get +1/+1 until end of turn", StringComparison.Ordinal)
        || words.Contains("that creature also gains hexproof", StringComparison.Ordinal)
        || words.EndsWith("that creature gains lifelink until end of turn", StringComparison.Ordinal)
        || words.StartsWith("untap target creature. It gets ", StringComparison.Ordinal)
        || words.EndsWith("to another target creature", StringComparison.Ordinal)
        || words.EndsWith("destroy another target land", StringComparison.Ordinal)
        || words.EndsWith("return another target nonland permanent to its owner's hand", StringComparison.Ordinal)
        || words.EndsWith("return another target permanent card from your graveyard to your hand", StringComparison.Ordinal);

    // Each board checks the printed result, with objects unique to each cast or copy.
    private static async Task CastReference(TestGame game, Table table, Card spell, string words, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine)
    {
        var (you, owner) = (table.You, table.Owner);
        var copy = table.Variant == Variant.Copy;
        var caster = copy ? owner : you;
        var foe = game.Players.FirstOrDefault(player => player != caster && (!copy || player != you)) ?? you;
        var discarded = game.Record<DiscardedEvent>();
        var hits = game.Record<DamageDealtEvent>();
        DiscardInstructionGame.FillHands(game);
        var halves = words.Split(ExtraSentence, StringSplitOptions.None);
        var home = halves[0];
        var bonus = halves[1];
        var damage = bonus.Contains(" damage", StringComparison.Ordinal) ? Number(bonus, @"\d+(?= damage)") : 0;
        var discard = home.StartsWith("target player discards ", StringComparison.Ordinal);
        var takesGrave = bonus.EndsWith("from your graveyard to your hand", StringComparison.Ordinal);
        var jilt = !takesGrave && bonus.EndsWith("another target creature", StringComparison.Ordinal);
        var destroyLands = home == "destroy target land";
        var bouncePermanents = home == "return target nonland permanent to its owner's hand";
        var takesAnother = jilt || takesGrave || destroyLands || bouncePermanents;
        var gift = home.StartsWith("untap target creature.", StringComparison.Ordinal);
        var shield = home.StartsWith("target creature you control gets ", StringComparison.Ordinal);
        var lifelink = bonus == "that creature gains lifelink until end of turn";
        var usingCreature = gift || shield || lifelink;
        var priorLife = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var original = Arrange(caster);
        var copied = copy ? Arrange(you) : null;

        object[] Targets(Lane lane, bool payKicker) => discard ? [foe]
            : takesAnother ? payKicker ? [lane.First, lane.Second] : [lane.First]
            : usingCreature ? [lane.First]
            : [];

        async Task Cast(bool kick)
        {
            Pay(game, caster, spell, kick);
            foreach (var target in Targets(original, kick)) game.Script(caster).QueueTargets([target]);
            Assert.True(await CastIt(game, caster, owner, spell, kick), $"{spell.Name}, kicked {kick}");
        }

        if (!omitLine)
        {
            if (countered)
            {
                await Cast(true);
                await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
                await game.ResolveAsync();
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
                kicked = false;
            }

            await Cast(kicked);
            if (takesAnother && kicked)
                Assert.DoesNotContain(original.First, game.Script(caster).TargetRequestsSeen[^1].LegalCandidates);
            if (restInPeace && takesGrave) await game.EnterAsync(foe, ScenarioKit.GraveyardReplacement);
            else if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
            if (copied is not null)
                await ScenarioKit.CopyAndResolve(game, you, Targets(copied, kicked));
            else await game.ResolveAsync();
        }
        Verify(scene, Check);
        return;

        Lane Arrange(Player seat)
        {
            if (takesGrave)
                return new(seat, game.Place(seat, Giant, ZoneType.Graveyard), game.Place(seat, Ring, ZoneType.Graveyard),
                    game.Place(seat, Bears, ZoneType.Graveyard));
            if (destroyLands)
                return new(seat, game.Place(foe, "Forest"), game.Place(foe, "Island"), game.Place(foe, "Swamp"));
            if (jilt || bouncePermanents)
                return new(seat, game.Place(foe, Giant), game.Place(foe, Bears), game.Place(foe, Courser));
            var first = (Permanent)game.Place(seat, Giant);
            var second = game.Place(seat, Bears);
            if (gift) first.Tap();
            return new(seat, first, second, game.Place(foe, Courser));
        }

        void Check()
        {
            var resolves = !omitLine;
            var times = resolves ? copy ? 2 : 1 : 0;
            if (discard)
            {
                var n = kicked && bonus.Contains(" instead", StringComparison.Ordinal) ? Count(bonus) : Count(home);
                Assert.Equal(Math.Min(5, n * times), discarded.Count(item => item.Player == foe));
                Assert.All(discarded, item => Assert.Same(foe, item.Player));
                Assert.Equal(priorLife[foe] - (kicked ? damage * times : 0), foe.LifeTotal);
                return;
            }

            foreach (var lane in copied is null ? [original] : new[] { original, copied })
            {
                if (takesGrave)
                {
                    // Rest in Peace replaces both returns by leaving no legal graveyard target.
                    var moved = resolves && !restInPeace;
                    Assert.Equal(moved ? ZoneType.Hand : restInPeace && resolves ? ZoneType.Exile : ZoneType.Graveyard, lane.First.Zone);
                    Assert.Equal(moved && kicked ? ZoneType.Hand : restInPeace && resolves ? ZoneType.Exile : ZoneType.Graveyard,
                        lane.Second.Zone);
                    Assert.Equal(priorLife[lane.Controller] + (moved ? 2 : 0), lane.Controller.LifeTotal);
                }
                else if (destroyLands || bouncePermanents)
                {
                    var destination = destroyLands ? restInPeace ? ZoneType.Exile : ZoneType.Graveyard : ZoneType.Hand;
                    Assert.Equal(resolves ? destination : ZoneType.Battlefield, lane.First.Zone);
                    Assert.Equal(resolves && kicked ? destination : ZoneType.Battlefield, lane.Second.Zone);
                    Assert.Equal(ZoneType.Battlefield, lane.Bystander.Zone);
                }
                else if (jilt)
                {
                    Assert.Equal(resolves ? ZoneType.Hand : ZoneType.Battlefield, lane.First.Zone);
                    Assert.Equal(resolves && kicked ? restInPeace ? ZoneType.Exile : ZoneType.Graveyard : ZoneType.Battlefield,
                        lane.Second.Zone);
                    Assert.Equal(resolves && kicked ? 2 : 0,
                        hits.Where(hit => ReferenceEquals(hit.TargetCard, lane.Second)).Sum(hit => hit.Amount));
                }
                else
                {
                    var power = gift && kicked ? Number(bonus, @"[+-]\d+(?=/)") : Number(home, @"[+-]\d+(?=/)");
                    var toughness = gift && kicked ? Number(bonus, @"(?<=/)[+-]\d+") : Number(home, @"(?<=/)[+-]\d+");
                    if (bonus.StartsWith("they get ", StringComparison.Ordinal) && kicked)
                    {
                        power += Number(bonus, @"[+-]\d+(?=/)");
                        toughness += Number(bonus, @"(?<=/)[+-]\d+");
                    }
                    var first = (Permanent)lane.First;
                    var second = (Permanent)lane.Second;
                    Assert.Equal((3 + (resolves ? power : 0), 3 + (resolves ? toughness : 0)),
                        (first.GetEffectivePower(), first.GetEffectiveToughness()));
                    Assert.Equal((2 + (resolves && !usingCreature ? power : 0), 2 + (resolves && !usingCreature ? toughness : 0)),
                        (second.GetEffectivePower(), second.GetEffectiveToughness()));
                    if (gift) Assert.Equal(!resolves, first.IsTapped);
                    Assert.Equal(resolves && kicked && bonus.Contains("trample", StringComparison.Ordinal), first.HasEffectiveKeyword("Trample"));
                    Assert.Equal(resolves && kicked && shield, first.HasEffectiveKeyword("Hexproof"));
                    Assert.Equal(resolves && kicked && lifelink, first.HasEffectiveKeyword("Lifelink"));
                    Assert.Equal(resolves && home.Contains("first strike", StringComparison.Ordinal), first.HasEffectiveKeyword("First Strike"));
                    if (!ReferenceEquals(lane.Bystander.Controller, caster) && (!copy || lane.Bystander.Controller != you))
                        Assert.Equal(3, ((Permanent)lane.Bystander).GetEffectivePower());
                }
            }
        }

        static int Count(string text) => text.Contains("discards a card", StringComparison.Ordinal)
            ? 1 : text.Contains("discards two cards", StringComparison.Ordinal) ? 2 : 3;

        static int Number(string text, string pattern) =>
            int.TryParse(Regex.Match(text, pattern).Value, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    private sealed record Lane(Player Controller, Card First, Card Second, Card Bystander);
}
