using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DeclarationRequirementInstructionGame : TriggerInstructionGame
{
    internal override string Id => DeclarationRequirementRow.Partition;

    internal override IReadOnlyList<string> Words => ["target creature attacks this turn if able"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.StartsWith("target creature ", StringComparison.OrdinalIgnoreCase)
            && !words.StartsWith("up to one target creature ", StringComparison.OrdinalIgnoreCase)
            && !words.StartsWith("you may have target creature ", StringComparison.OrdinalIgnoreCase)) return;
        var target = DeclarationWitness.Place(game, Opponents(game, you)[^1]);
        for (var i = 0; i < 4; i++)
        {
            game.Script(you).QueueTargets([target]);
            if (words.StartsWith("you may have ", StringComparison.OrdinalIgnoreCase))
                game.Script(you).QueueYesNo(true);
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var foe = Opponents(game, you)[^1];
        var candidates = foe.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => p.IsEffectivelyCreature()).ToArray();
        if (words.Contains(" blocks ", StringComparison.Ordinal)
            || words.StartsWith("you may have ", StringComparison.Ordinal))
            return times =>
            {
                Assert.Equal(source.IsPresentOnBattlefield ? times : 0,
                    candidates.Sum(blocker => DeclarationWitness.Blocks(game, blocker, source)));
                if (words.Contains("defending player controls", StringComparison.Ordinal) && times > 0)
                {
                    var offer = new BlockRequest(foe, [source], candidates, game.Services.Effects,
                        game.Services.AttackRestrictions);
                    game.Script(foe).QueueBlockers(offer.Default);
                }
            };
        if (words.EndsWith(" do so", StringComparison.Ordinal))
        {
            var attacker = words.Contains("target creature", StringComparison.Ordinal)
                ? you.Zones.Battlefield.CardsView.OfType<Permanent>().Last(p => p != source && p.Name == "Grizzly Bears")
                : source;
            return times =>
            {
                if (!attacker.IsPresentOnBattlefield) return;
                Assert.NotEmpty(candidates);
                Assert.All(candidates, blocker => Assert.Equal(times, DeclarationWitness.Blocks(game, blocker, attacker)));
            };
        }
        return times => Assert.Equal(times, candidates.Sum(attacker => DeclarationWitness.Attacks(game, attacker, you)));
    }

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words.EndsWith(" do so", StringComparison.Ordinal))
        {
            DeclarationWitness.Place(game, Opponents(game, you)[^1]);
            if (words.Contains("target creature", StringComparison.Ordinal))
            {
                var attacker = DeclarationWitness.Place(game, you);
                for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([attacker]);
            }
        }
        Arrange(game, you, source, head, words);
    }
}
