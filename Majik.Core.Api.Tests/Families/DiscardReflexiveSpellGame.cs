using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each resolving spell makes its own discard and chooses its own target only if its reflexive trigger fires.</summary>
internal sealed class DiscardReflexiveSpellGame : BoardSpellGame
{
    internal override string Row => DiscardReflexiveSpellRow.Key;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words =>
        "draw a card, then you may discard a card. When you discard a nonland card this way, Instruction Fixture deals 3 damage to target creature";
    internal override IEnumerable<string> OtherWords =>
    [
        "draw a card, then you may discard a card. When you discard a land card this way, Instruction Fixture deals 3 damage to target creature",
        "draw a card, then you may discard a card. When you discard a nonland card this way, Instruction Fixture deals 4 damage to target creature",
        "draw a card, then you may discard a card. If you discarded a nonland card this way, Instruction Fixture deals 3 damage to target creature",
        "draw a card, then you may discard a card. When you discard a nonland card this way, your opponent deals 3 damage to target creature",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var targets = new List<Permanent>();
        var cards = new List<ICard>();
        var byCaster = new Dictionary<Player, Queue<Permanent>>();
        var discards = game.Record<DiscardedEvent>();
        foreach (var caster in casters)
        {
            var discard = game.Place(caster, "Colossal Dreadmaw", ZoneType.Hand);
            var target = (Permanent)game.Place(foe, "Ancient Brontodon");
            cards.Add(discard);
            targets.Add(target);
            game.Script(caster).QueueFromHand(discard);
            if (!byCaster.TryGetValue(caster, out var next))
                byCaster.Add(caster, next = new Queue<Permanent>());
            next.Enqueue(target);
        }
        foreach (var (caster, next) in byCaster)
        {
            var script = game.Script(caster);
            var otherwise = script.OtherTargets;
            script.OtherTargets = request => request.Effect is EffectDef.DealDamage && next.TryPeek(out var target)
                && request.LegalCandidates.Contains(target) ? [next.Dequeue()]
                : otherwise?.Invoke(request) ?? request.LegalCandidates.Take(request.MinTargets).ToArray();
        }

        var expectedDamage = words.Contains("that card's mana value", StringComparison.Ordinal) ? 6 : 3;
        return new Board(
            () => $"{discards.Count(d => cards.Contains(d.Card))}/{string.Join(",", targets.Select(t => t.MarkedDamage))}",
            $"{casters.Count}/{string.Join(",", Enumerable.Repeat(expectedDamage, casters.Count))}");
    }
}
