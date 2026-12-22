using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a chapter of one effect does in the proof game: how to set it up, what to count and what to check.</summary>
internal abstract class ChapterEffectProof
{
    /// <summary>What <see cref="Done"/> rises by when a chapter resolves.</summary>
    internal abstract int EachTime { get; }

    /// <summary>Set up before the chapter triggers.</summary>
    internal virtual void BeforeChapter() { }

    /// <summary>How much the effect has done in this game.</summary>
    internal abstract int Done();

    internal abstract void Check();

    internal static ChapterEffectProof For(EffectDef effect, Scene scene) => effect switch
    {
        EffectDef.CreateCreatureTokens tokens => new Tokens(tokens, scene),
        EffectDef.DealDamage damage => new Damage(damage, scene),
        _ => throw new NotSupportedException($"No chapter proof for {effect.GetType().Name}."),
    };

    /// <summary>Wordings near <paramref name="words"/> that the family does not read.</summary>
    internal static IEnumerable<string> Mutations(EffectDef effect, string words)
    {
        if (effect is EffectDef.CreateCreatureTokens token)
        {
            string Sized(int power, int toughness) => words.Replace($"{token.Power}/{token.Toughness}",
                $"{power.ToString(CultureInfo.InvariantCulture)}/{toughness.ToString(CultureInfo.InvariantCulture)}",
                StringComparison.Ordinal);
            yield return Sized(token.Power + 1, token.Toughness);
            yield return Sized(token.Power, token.Toughness + 1);
            yield return words.Replace("creature token", "artifact creature token", StringComparison.Ordinal);
            yield return token.Keywords.Count == 0 ? $"{words} with flying" : words.Replace(" with flying", "", StringComparison.Ordinal);
            yield return words.Replace("create ", "Create ", StringComparison.Ordinal);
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

        internal override int EachTime => ((QuantityDef.Fixed)token.Count).Value;

        internal override int Done() => Made.Count;

        internal override void Check()
        {
            foreach (var made in Made)
            {
                made.GetEffectivePower().Should().Be(token.Power);
                made.GetEffectiveToughness().Should().Be(token.Toughness);
                CardColors.GetColors(made).Should().Equal(token.Color);
                made.HasEffectiveKeyword("Flying").Should().Be(token.Keywords.Contains("Flying"));
            }
        }
    }

    /// <summary>A wall on each side, and each recipient's damage as it is dealt (CR 120.3).</summary>
    private sealed class Damage : ChapterEffectProof
    {
        private readonly Scene _scene;
        private readonly int _amount;
        private readonly List<ICard> _walls;
        private readonly List<DamageDealtEvent> _dealt;

        internal Damage(EffectDef.DealDamage damage, Scene scene)
        {
            _scene = scene;
            _amount = ((QuantityDef.Fixed)damage.Amount).Value;
            _walls = [.. scene.Game.Players.Select(p => (ICard)scene.Game.Place(p, "Wall of Stone"))];
            _dealt = scene.Game.Record<DamageDealtEvent>();
        }

        internal override int EachTime => _walls.Count + _scene.Game.Players.Count - 1;

        internal override int Done() => _dealt.Count;

        internal override void Check()
        {
            _dealt.Should().OnlyContain(d => d.Amount == _amount);
            _dealt.Select(d => d.TargetPlayer).Where(p => p is not null).Should().OnlyContain(p => !ReferenceEquals(p, _scene.You));
            _dealt.Where(d => d.TargetCard is not null).Select(d => d.TargetCard).Distinct().Should().BeEquivalentTo(_walls);
        }
    }
}
