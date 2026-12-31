using Majik.Core.Abilities;
using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class FixedGroupDamageEffectGame : TriggeredEffectGame
{
    private sealed record Witness(FixedGroupDamageWords Printed, Player Controller, Func<Permanent?> Source,
        List<DamageDealtEvent> Receipts)
    {
        public object[] Recipients { get; set; } = [];
        public DamageSourceInfo? DamageSource { get; set; }
        public int Before { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, Witness> _games = [];
    private readonly ConditionalWeakTable<Permanent, Witness> _changed = [];

    internal override string Id => "fixed-group-damage";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "it deals 2 damage to each creature and each player");

    internal override TriggeredWords? Read(string trigger, string effect) => FixedGroupDamageWords.Read(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var read = FixedGroupDamageWords.Read(words.OwnWords!)!;
        read.Arrange(game, you);
        _games.AddOrUpdate(game, new(read, you, source, game.Record<DamageDealtEvent>()));
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var witness = _games.GetValue(game, _ => throw new InvalidOperationException("The damage game was not arranged."));
        var source = witness.Source();
        var firing = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().FirstOrDefault(ability => source is not null && ability.Source == source);
        witness.DamageSource = source is null ? null
            : firing?.SourceObject is { } original ? DamageSourceInfo.Of(source, original)
            : DamageSourceInfo.Of(source);
        witness.Recipients = witness.Printed.Recipients(game, witness.Controller, source, witness.DamageSource);
        witness.Before = witness.Receipts.Count;
        foreach (var card in witness.Recipients.OfType<Permanent>())
            _changed.AddOrUpdate(card, witness);
    }

    internal override bool ChangesUnnamed(Permanent permanent) => _changed.TryGetValue(permanent, out _);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var witness = _games.GetValue(game, _ => throw new InvalidOperationException("The damage game was not arranged."));
        var source = witness.Source();
        var hits = witness.Receipts.Skip(witness.Before)
            .Where(hit => hit.DamageType == DamageType.Ability && hit.SourceCard == source).ToArray();
        witness.Printed.Check(hits, firings, witness.Recipients);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            var loss = hits.Where(hit => hit.TargetPlayer == seat).Sum(hit => hit.Amount);
            var gain = witness.DamageSource is { Lifelink: true, Controller: var controller } && controller == seat
                ? hits.Sum(hit => hit.Amount) : 0;
            Assert.Equal(was[i].Life - loss + gain, now[i].Life);
            Assert.Equal(was[i].Hand.Count, now[i].Hand.Count);
        }
    }
}
