using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SeparateTargetDamageInstructionGame : TriggerInstructionGame
{
    private const string Body = " deals 4 damage to any target and 3 damage to each of up to two other targets";
    private readonly PerGame<Permanent[]> _recipients = new();

    internal override string Id => "separate-target-damage";
    internal override IReadOnlyList<string> Words => ["this creature" + Body, "it" + Body];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("it ", StringComparison.Ordinal) && !at.ItNamesSourceFor(head)
            ? "CR 603.2: the event must name the source to use it as the antecedent." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var foe = Opponents(game, you)[^1];
        var recipients = new[] { Bulwark(game, foe), Bulwark(game, foe), Bulwark(game, foe) };
        _recipients[game] = recipients;
        for (var i = 0; i < 4; i++)
        {
            game.Script(you).QueueTargets([recipients[0]]);
            game.Script(you).QueueTargets([recipients[1], recipients[2]]);
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var recipients = _recipients[game];
        var hits = game.Record<DamageDealtEvent>();
        return times =>
        {
            Assert.Equal(4 * times, hits.Where(hit => hit.SourceCard == source && hit.TargetCard == recipients[0]).Sum(hit => hit.Amount));
            Assert.Equal(3 * times, hits.Where(hit => hit.SourceCard == source && hit.TargetCard == recipients[1]).Sum(hit => hit.Amount));
            Assert.Equal(3 * times, hits.Where(hit => hit.SourceCard == source && hit.TargetCard == recipients[2]).Sum(hit => hit.Amount));
        };
    }

    private static Permanent Bulwark(TestGame game, Player owner) => (Permanent)game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bulwark", "", 0, 20).Build(), owner));
}
