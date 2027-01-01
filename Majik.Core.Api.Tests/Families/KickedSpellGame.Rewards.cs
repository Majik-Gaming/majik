using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class KickedSpellGame
{
    private enum Reward { Damage, Indestructible, ReturnTapped, Stun }

    internal const string Stall = "Stall for Time";

    private static Reward? RewardOf(string words) => words switch
    {
        "destroy target artifact or enchantment. If this spell was kicked, it deals damage equal to that permanent's mana value to target creature" => Reward.Damage,
        "target creature you control gains indestructible until end of turn. If this spell was kicked, instead any number of target creatures you control gain indestructible until end of turn" => Reward.Indestructible,
        "return target creature card from your graveyard to your hand. If this spell was kicked, instead put that card onto the battlefield tapped" => Reward.ReturnTapped,
        "tap up to two target creatures. If this spell was kicked, put a stun counter on each of those creatures" => Reward.Stun,
        _ => null,
    };

    private static async Task CastReward(TestGame game, Table table, Card spell, Reward reward, bool kicked,
        bool restInPeace, bool countered, Scene? scene, bool omitLine)
    {
        var copy = table.Variant == Variant.Copy;
        var caster = copy ? table.Owner : table.You;
        var foe = game.Players.First(player => player != caster);
        var hits = game.Record<DamageDealtEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var original = Arrange(caster);
        var copied = copy ? Arrange(table.You) : null;
        var atDraw = new List<bool>();
        if (reward == Reward.Stun && scene is null)
            game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
            {
                var lane = draw.Player == caster ? original : copied!;
                atDraw.Add(IsStalled(lane.First) && IsStalled(lane.Second));
            });
        var other = (Permanent)game.Place(game.Players.Last(), Giant);

        object[][] Targets(Lane lane, bool paid) => reward switch
        {
            Reward.Damage when paid => [[lane.First], [lane.Second]],
            Reward.Indestructible when paid => [[lane.First, lane.Second]],
            Reward.Stun => [[lane.First, lane.Second]],
            _ => [[lane.First]],
        };

        async Task Cast(bool paid)
        {
            Pay(game, caster, spell, paid);
            foreach (var group in Targets(original, paid)) game.Script(caster).QueueTargets(group);
            Assert.True(await CastIt(game, caster, table.Owner, spell, paid), $"{spell.Name}, kicked {paid}");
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
            if (restInPeace) await game.EnterAsync(foe, ScenarioKit.GraveyardReplacement);
            if (copied is not null)
            {
                var stackSpell = game.Services.Stack.Top!;
                game.Script(table.You).QueueTargets([stackSpell]);
                foreach (var target in Targets(copied, kicked).SelectMany(group => group))
                    game.Script(table.You).QueueTargets([target]);
                var reverberate = game.Place(table.You, ScenarioKit.SpellCopier, ZoneType.Hand);
                game.AddMana(table.You, "RR");
                Assert.True(await game.CastAsync(table.You, reverberate));
            }
            await game.ResolveAsync();
        }
        Verify(scene, Check);
        return;

        Lane Arrange(Player seat) => reward switch
        {
            Reward.Damage => new(seat, game.Place(foe, "Icy Manipulator"), game.Place(foe, Giant), game.Place(foe, Bears)),
            Reward.Indestructible => new(seat, game.Place(seat, Giant), game.Place(seat, Bears), game.Place(seat, Courser)),
            Reward.Stun => new(seat, game.Place(foe, Giant), game.Place(foe, Bears), game.Place(foe, Courser)),
            _ => new(seat, game.Place(seat, Giant, ZoneType.Graveyard),
                game.Place(seat, Bears, ZoneType.Graveyard), game.Place(seat, Courser, ZoneType.Graveyard)),
        };

        bool IsStalled(Card card) => ((Permanent)card).IsTapped
            && ((Permanent)card).Counters.Count(CounterType.Stun) == (kicked ? 1 : 0);

        void Check()
        {
            foreach (var lane in copied is null ? [original] : new[] { original, copied })
            {
                var destination = restInPeace ? ZoneType.Exile : ZoneType.Graveyard;
                switch (reward)
                {
                    case Reward.Damage:
                        Assert.Equal(omitLine ? ZoneType.Battlefield : destination, lane.First.Zone);
                        Assert.Equal(!omitLine && kicked ? destination : ZoneType.Battlefield, lane.Second.Zone);
                        Assert.Equal(!omitLine && kicked ? 4 : 0,
                            hits.Where(hit => hit.TargetCard == lane.Second).Sum(hit => hit.Amount));
                        break;
                    case Reward.Indestructible:
                        Assert.Equal(!omitLine, ((Permanent)lane.First).HasEffectiveKeyword("Indestructible"));
                        Assert.Equal(!omitLine && kicked, ((Permanent)lane.Second).HasEffectiveKeyword("Indestructible"));
                        Assert.False(((Permanent)lane.Bystander).HasEffectiveKeyword("Indestructible"));
                        break;
                    case Reward.Stun:
                        Assert.True(IsStalled(lane.First));
                        Assert.True(IsStalled(lane.Second));
                        Assert.False(((Permanent)lane.Bystander).IsTapped);
                        Assert.Equal(0, ((Permanent)lane.Bystander).Counters.Count(CounterType.Stun));
                        break;
                    case Reward.ReturnTapped:
                        Assert.Equal(omitLine ? ZoneType.Graveyard : restInPeace ? ZoneType.Exile
                            : kicked ? ZoneType.Battlefield : ZoneType.Hand, lane.First.Zone);
                        if (!omitLine && !restInPeace && kicked)
                            Assert.True(Assert.IsAssignableFrom<Permanent>(lane.First).IsTapped);
                        Assert.Equal(restInPeace && !omitLine ? ZoneType.Exile : ZoneType.Graveyard, lane.Second.Zone);
                        break;
                }
            }
            if (reward == Reward.Stun && scene is null)
            {
                Assert.Equal(copy ? new[] { table.You, caster } : [caster], draws.Select(draw => draw.Player));
                Assert.All(atDraw, stopped => Assert.True(stopped));
            }
            Assert.False(other.HasEffectiveKeyword("Indestructible"));
            Assert.Equal(ZoneType.Battlefield, other.Zone);
        }
    }
}
