using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RegenerationEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, int>> _shields = [];

    internal override string Id => "regeneration";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "regenerate target creature");
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (InstructionGame.Read(effect) is not { Regenerates: true } instruction) return null;
        var subject = instruction.PermanentTarget is { } target ? "target " + target : effect switch
        {
            "regenerate it" => "it",
            "regenerate each creature you control" => "creatures you control",
            _ => "~",
        };
        return new(trigger, subject, 0, 0, [], null, 0, []) { Own = this };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        _shields.AddOrUpdate(game, game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().ToDictionary(card => card, card => card.RegenerationShieldCount));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        foreach (var (card, before) in _shields.GetValue(game, _ => []))
            Assert.Equal(before + (named.Contains(card) && card.IsPresentOnBattlefield ? firings : 0),
                card.RegenerationShieldCount);
    }
}
