using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a chapter of one effect does in the proof game: how to set it up, what to count and what to check.</summary>
internal abstract partial class ChapterEffectProof
{
    internal virtual void BeforeChapter() { }

    internal virtual Task FinishChapter() => Task.CompletedTask;

    /// <summary>What <see cref="Done"/> rises by when a chapter of <paramref name="expected"/> resolves.</summary>
    internal abstract int EachTime(EffectDef expected);

    /// <summary>How much the effect has done in this game.</summary>
    internal abstract int Done();

    /// <summary>What the game did against <paramref name="expected"/>, the effect of the reading that is checked (not the
    /// one played), after <paramref name="turns"/> turns were run.</summary>
    internal abstract void Check(EffectDef expected, int turns);

    internal static ChapterEffectProof For(ChapterDef frame, Scene scene) => frame.Effect switch
    {
        EffectDef.ExileFromGraveyards { Then: not null } => new GraveyardExile(scene),
        EffectDef.Destroy or EffectDef.Exile => new Removal(frame, scene),
        EffectDef.ExileThenReturn => new DelayedReturn(scene),
        EffectDef.CreateCreatureTokens tokens => new Tokens(tokens, scene),
        EffectDef.DealDamage => new Damage(scene),
        EffectDef.DiscardThenDrawThatMany => new Loot(frame.Chapters.Count, scene),
        EffectDef.PlayerSacrifices { Who: Drawers.Each { Group: DamagedPlayers.Opponents } } sacrifice =>
            new OpponentSacrifices(sacrifice, frame.Chapters.Count, scene),
        EffectDef.MayPutFromHand => new ConditionalHandEntry(scene),
        EffectDef.PutCounters => new BoundedChapterCounters(frame, scene),
        _ => throw new NotSupportedException($"No chapter proof for {frame.Effect?.GetType().Name}."),
    };

    /// <summary>Wordings near <paramref name="words"/> that the family does not read.</summary>
    internal static IEnumerable<string> Mutations(EffectDef effect, string words)
    {
        if (effect is EffectDef.ExileFromGraveyards { Then: not null })
        {
            yield return words.Replace("target player's", "each player's", StringComparison.Ordinal);
            yield return words.Replace("exiled this way", "in that graveyard", StringComparison.Ordinal);
        }
        else if (effect is EffectDef.Destroy or EffectDef.Exile)
        {
            yield return effect is EffectDef.Destroy
                ? words.Replace("destroy ", "exile ", StringComparison.Ordinal)
                : words.Replace("exile ", "destroy ", StringComparison.Ordinal);
            yield return words.Replace("target ", "up to one target ", StringComparison.Ordinal);
        }
        else if (effect is EffectDef.ExileThenReturn)
        {
            yield return words.Replace("one other target", "one target", StringComparison.Ordinal);
            yield return words.Replace("its owner's control", "your control", StringComparison.Ordinal);
            yield return words.Replace(" at the beginning of the next end step", "", StringComparison.Ordinal);
        }
        else if (effect is EffectDef.CreateCreatureTokens token)
        {
            string Sized(int power, int toughness) => words.Replace($"{token.Power}/{token.Toughness}",
                $"{power.ToString(CultureInfo.InvariantCulture)}/{toughness.ToString(CultureInfo.InvariantCulture)}",
                StringComparison.Ordinal);
            yield return Sized(token.Power + 1, token.Toughness);
            yield return Sized(token.Power, token.Toughness + 1);
            yield return words.Replace("creature token", "artifact creature token", StringComparison.Ordinal);
            yield return token.Keywords.Count == 0 ? $"{words} with flying"
                : words.Replace(" with " + token.Keywords[0].ToLowerInvariant(), "", StringComparison.Ordinal);
            yield return words.Replace("create ", "Create ", StringComparison.Ordinal);
        }
        else if (effect is EffectDef.DiscardThenDrawThatMany)
        {
            yield return words.Replace("that many cards", "that many cards plus one", StringComparison.Ordinal);
            yield return words.Replace("any number of cards", "a card", StringComparison.Ordinal);
            yield return words.Replace("draw that many cards", "draw two cards", StringComparison.Ordinal);
            yield return words.Replace("discard", "Discard", StringComparison.Ordinal);
            yield return words.Replace("; ", ", ", StringComparison.Ordinal);
        }
        else if (effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed { Value: var amount } })
        {
            yield return words.Replace($"deals {amount}", $"deals {amount + 1}", StringComparison.Ordinal);
            yield return words.Replace("each opponent", "each player", StringComparison.Ordinal);
            yield return words.Replace(" and each opponent", "", StringComparison.Ordinal);
            yield return words.Replace("each creature and", "each planeswalker and", StringComparison.Ordinal);
            yield return words.Replace("~", "This Saga", StringComparison.Ordinal);
        }
    }

    private sealed class Tokens(EffectDef.CreateCreatureTokens token, Scene scene) : ChapterEffectProof
    {
        private List<Permanent> Made => ChapterSagaGame.Tokens(scene.You, token.Subtypes[0].ToString());

        internal override int EachTime(EffectDef expected) => (EffectDef.CreateCreatureTokens)expected switch
        {
            { Count: QuantityDef.Fixed count } => count.Value,
            { OpponentMultiplier: { } each } => each * (scene.Game.Players.Count - 1),
            _ => throw new NotSupportedException("The chapter proof needs the printed token count."),
        };

        internal override int Done() => Made.Count;

        internal override void Check(EffectDef expected, int turns)
        {
            var wanted = (EffectDef.CreateCreatureTokens)expected;
            foreach (var made in ChapterSagaGame.Tokens(scene.You, wanted.Subtypes[0].ToString()))
            {
                made.GetEffectivePower().Should().Be(wanted.Power);
                made.GetEffectiveToughness().Should().Be(wanted.Toughness);
                CardColors.GetColors(made).Should().Equal(wanted.Colors);
                made.GetEffectiveSubtypes().Should().Equal(wanted.Subtypes);
                CurrentCharacteristics.Types(made).Should().BeEquivalentTo(wanted.ExtraTypes.Prepend(CardType.Creature));
                made.TokenDefinition!.Keywords.Should().BeEquivalentTo(wanted.Keywords);
                made.Owner.Should().BeSameAs(scene.You);
                made.Controller.Should().BeSameAs(scene.You);
            }
        }
    }

    private sealed class OpponentSacrifices : ChapterEffectProof
    {
        private readonly List<Card> _picks = [];
        private readonly Card _own;
        private readonly Card _otherKind;
        private readonly int _opponents;

        internal OpponentSacrifices(EffectDef.PlayerSacrifices effect, int chapters, Scene scene)
        {
            var card = PlayerSacrificesSpellGame.PermanentThat(scene.Game, effect.What);
            _own = scene.Game.Place(scene.You, card);
            _otherKind = scene.Game.Place(scene.Game.Bob, "Forest");
            var opponents = scene.Game.Players.Where(player => player != scene.You).ToList();
            _opponents = opponents.Count;
            foreach (var player in opponents)
                for (var chapter = 0; chapter < chapters; chapter++)
                {
                    var pick = scene.Game.Place(player, card);
                    _picks.Add(pick);
                    scene.Game.Script(player).QueueChoice(options => options.Contains(pick) ? [pick] : options.Take(1).ToArray());
                }
        }

        internal override int EachTime(EffectDef expected) => _opponents;
        internal override int Done() => _picks.Count(card => card.Zone == ZoneType.Graveyard);

        internal override void Check(EffectDef expected, int turns)
        {
            _own.Zone.Should().Be(ZoneType.Battlefield);
            if (expected is EffectDef.PlayerSacrifices sacrifice && !sacrifice.Matches((Permanent)_otherKind))
                _otherKind.Zone.Should().Be(ZoneType.Battlefield);
            _picks.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        }
    }

    /// <summary>Two cards discarded at each chapter, then as many drawn; the turn's own draw is not the chapter's.</summary>
    private sealed class Loot : ChapterEffectProof
    {
        private const int Thrown = 2;
        private readonly List<DiscardedEvent> _discards;
        private readonly List<CardDrawnEvent> _draws;

        internal Loot(int chapters, Scene scene)
        {
            for (var i = 0; i < 20; i++) scene.Game.Place(scene.You, "Forest", ZoneType.Library);
            for (var i = 0; i < 4; i++) scene.Game.Place(scene.You, "Forest", ZoneType.Hand);
            var script = scene.Game.Script(scene.You);
            for (var chapter = 0; chapter < chapters; chapter++)
            {
                for (var i = 0; i < Thrown; i++) script.QueueFromHand(hand => hand[0]);
                script.QueueFromHand((ICard?)null);
            }

            _discards = scene.Game.Record<DiscardedEvent>();
            _draws = scene.Game.Record<CardDrawnEvent>();
        }

        internal override int EachTime(EffectDef expected) => Thrown;

        internal override int Done() => _discards.Count;

        // Each turn after the first draws a card of its own.
        internal override void Check(EffectDef expected, int turns)
        {
            expected.Should().BeOfType<EffectDef.DiscardThenDrawThatMany>();
            _draws.Count.Should().Be(_discards.Count + turns, "a card is drawn for each one discarded");
        }
    }

    /// <summary>A wall on each side, and each recipient's damage as it is dealt (CR 120.3).</summary>
    private sealed class Damage : ChapterEffectProof
    {
        private readonly Scene _scene;
        private readonly List<ICard> _walls;
        private readonly List<DamageDealtEvent> _dealt;

        internal Damage(Scene scene)
        {
            _scene = scene;
            _walls = [.. scene.Game.Players.Select(p => (ICard)scene.Game.Place(p, "Wall of Stone"))];
            _dealt = scene.Game.Record<DamageDealtEvent>();
        }

        internal override int EachTime(EffectDef expected) => _walls.Count + _scene.Game.Players.Count - 1;

        internal override int Done() => _dealt.Count;

        internal override void Check(EffectDef expected, int turns)
        {
            var amount = ((QuantityDef.Fixed)((EffectDef.DealDamage)expected).Amount).Value;
            _dealt.Should().OnlyContain(d => d.Amount == amount);
            _dealt.Select(d => d.TargetPlayer).Where(p => p is not null).Should().OnlyContain(p => !ReferenceEquals(p, _scene.You));
            _dealt.Where(d => d.TargetCard is not null).Select(d => d.TargetCard).Distinct().Should().BeEquivalentTo(_walls);
        }
    }
}
