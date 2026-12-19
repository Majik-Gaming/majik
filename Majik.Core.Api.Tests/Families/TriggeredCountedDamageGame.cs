using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>An independently arranged game for a counted damage line. A match deals its controller's current count,
/// even after the entry that triggered it has left (CR 603.6a, 608.2h).</summary>
internal static class TriggeredCountedDamageGame
{
    internal static CardSubtype Kind(TriggeredWords words) =>
        Enum.Parse<CardSubtype>(TriggeredLineGames.EntryOf(words.Trigger)!.Noun);

    internal static async Task Play(TestGame game, Player you, Player foe, TriggeredWords words,
        Func<Permanent> enterSource, Func<Permanent> placeSource, bool leaves = false, bool doubleDamage = false)
    {
        var subtype = Kind(words);
        game.Place(you, Creature(you, subtype, "Earlier"));
        game.Place(foe, Creature(foe, subtype, "Opposing permanent"));
        game.Place(you, "Grizzly Bears");
        var events = game.Record<DamageDealtEvent>();
        if (doubleDamage) game.Services.Replacements.Register(new DamageDoubleReplacement(intent => intent.SourceController == you));
        game.Script(you).QueueTargets([foe]);

        Permanent source;
        Permanent dealer;
        if (words.EntersItself)
        {
            dealer = source = enterSource();
        }
        else
        {
            source = placeSource();
            dealer = game.Enter(you, Creature(you, subtype, "Entrant"));
        }

        game.Enter(foe, Creature(foe, subtype, "Opposing entrant"));
        game.Enter(you, "Grizzly Bears");
        var dealerObject = dealer.Ref;
        if (leaves)
        {
            game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
            game.Leave(dealer, ZoneType.Exile);
            if (!ReferenceEquals(source, dealer)) game.Leave(source, ZoneType.Exile);
        }

        var life = foe.LifeTotal;
        var yourLife = you.LifeTotal;
        await game.ResolveAsync();

        var amount = (leaves ? 1 : 2) * (doubleDamage ? 2 : 1);
        var hit = events.Should().ContainSingle(e => e.TargetPlayer == foe).Subject;
        events.Should().ContainSingle("only the controlled, matching entry fires");
        hit.SourceCard.Should().BeSameAs(dealer);
        hit.ExplicitSource!.Object.Should().Be(dealerObject);
        hit.Amount.Should().Be(amount);
        foe.LifeTotal.Should().Be(life - amount);
        if (leaves) you.LifeTotal.Should().Be(yourLife + amount, "the departed dealer still had lifelink");
    }

    internal static Permanent Creature(Player owner, CardSubtype subtype, string name) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature(name, "{R}", 1, 6).WithSubtype(subtype).Build(), owner);
}
