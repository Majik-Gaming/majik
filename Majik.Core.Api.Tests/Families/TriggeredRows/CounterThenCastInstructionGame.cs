using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cast condition needs a cast entry, with an actual spell still under it (CR 603.3d, 603.4).</summary>
internal sealed class CounterThenCastInstructionGame : TriggerInstructionGame
{
    internal const string Head = "When this creature enters";
    internal const string Instruction = "counter target spell. If that spell is countered this way, exile it instead of "
        + "putting it into its owner's graveyard, then you may cast it without paying its mana cost";
    internal const string WordsWithCondition = "if you cast it, " + Instruction;
    internal const string Witness = "Dark Ritual";

    internal override string Id => "counter-then-cast";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        "CR 603.4, 608.2g: the separate cast-entry game supplies the required caster condition.";
    internal override IReadOnlyList<string> Words => [Instruction];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());
        var countered = game.Record<SpellCounteredEvent>();
        var casts = game.Record<SpellCastEvent>();
        return times =>
        {
            Assert.Equal(times, countered.Count(entry => entry.CounteredSpell == original));
            Assert.Equal(times, casts.Count(cast => cast.Spell.Card == original.Card && cast.Spell.Controller == you));
        };
    }

    internal async Task Play(TestGame game, Player you, Player foe, Card source, bool sourceLeaves = false,
        bool steal = false, bool copy = false)
    {
        game.SetTurn(foe);
        await ScenarioKit.Cast(game, foe, Witness, "B");
        var target = Assert.IsType<Spell>(game.Services.Stack.Top);
        game.AddMana(you, source.ManaCost);
        Assert.True(await game.CastAsync(you, source));
        game.Script(you).QueueTargets([target]);
        using var scope = game.Game.EnterScope();
        if (copy)
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, you);
            await CounterAbilityGame.ResolveTop(game);
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        }
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.PutPending(game, you);
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(you, trigger.Controller);
        var permanent = Assert.IsAssignableFrom<Permanent>(source);
        if (sourceLeaves) game.Leave(permanent, ZoneType.Exile);
        if (steal) permanent.ChangeController(foe);
        game.Script(you).QueueYesNo(true);
        var check = Watch(game, you, permanent, Instruction);
        await CounterAbilityGame.ResolveTop(game);
        check(1);
        await game.ResolveAsync();
        Assert.Contains(target.Card, foe.Zones.Graveyard.GetCards());
    }
}
