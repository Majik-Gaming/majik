using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ChosenTapXEffectGame : TriggeredEffectGame
{
    internal override string Id => "chosen-tap-x";

    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks",
        "you may tap X untapped Myr you control. If you do, ~ gets +X/+0 until end of turn and deals X damage to the player or planeswalker it's attacking");

    [GeneratedRegex(@"^you may tap X(?<other> other)? untapped (?<noun>.+) you control\. If you do, ~ gets \+X/\+0 until end of turn and deals X damage to the player or planeswalker it's attacking$")]
    private static partial Regex Printed();

    private sealed class TapGame(Permanent[] payers, Func<Permanent?> source, IReadOnlyList<DamageDealtEvent> hits)
    {
        internal Permanent[] Payers { get; } = payers;
        internal Func<Permanent?> Source { get; } = source;
        internal IReadOnlyList<DamageDealtEvent> Hits { get; } = hits;
        internal int? Before { get; set; }
        internal int? After { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, TapGame> _games = new();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == "Whenever ~ attacks" && Printed().IsMatch(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var text = Printed().Match(words.OwnWords!);
        var noun = text.Groups["noun"].Value;
        var payers = Enumerable.Range(0, 3).Select(i => TapNouns.Fodder(game, you, noun, i)).ToArray();
        var decoy = (Permanent)game.Place(you, "Grizzly Bears");
        var seen = game.Record<DamageDealtEvent>();
        _games.Add(game, new(payers, source, seen));
        if (source() is { } attacker)
        {
            using var scope = game.Game.EnterScope();
            EffectDef.GrantKeywords.GrantTo(attacker, "Vigilance");
        }

        game.Script(you).QueueChoice(options =>
        {
            Assert.All(payers, payer => Assert.Contains(payer, options));
            if (!TapNouns.Names(noun, decoy)) Assert.DoesNotContain(decoy, options);
            if (source() is { Zone: ZoneType.Battlefield } present && TapNouns.Names(noun, present))
                Assert.Equal(!text.Groups["other"].Success, options.Contains(present));
            return [payers[0], payers[1]];
        });
    }

    internal override void Observe(TestGame game)
    {
        var state = _games.GetValue(game, _ => throw new InvalidOperationException("The tap fixture must be arranged first."));
        state.After = state.Source()?.GetEffectivePower();
        state.Before ??= state.After;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var state = _games.GetValue(game, _ => throw new InvalidOperationException("The tap fixture must be arranged first."));
        var defender = game.Players.First(seat => seat != you);
        var damage = 2 * firings;
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Life - (game.Players[seat] == defender ? damage : 0), now[seat].Life);
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
        }
        Assert.Equal(firings > 0, state.Payers[0].IsTapped);
        Assert.Equal(firings > 0, state.Payers[1].IsTapped);
        Assert.False(state.Payers[2].IsTapped);
        if (state.Source() is { Zone: ZoneType.Battlefield }) Assert.Equal(state.Before + damage, state.After);
        if (firings > 0)
        {
            var hit = Assert.Single(state.Hits, hit => hit.DamageType == DamageType.Ability);
            Assert.Same(state.Source(), hit.SourceCard);
            Assert.Same(defender, hit.TargetPlayer);
            Assert.Equal(damage, hit.Amount);
        }
    }
}
