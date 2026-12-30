using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

/// <summary>A keyword a static ability gives a player.</summary>
public enum PlayerKeyword
{
    /// <summary>CR 702.11.</summary>
    Hexproof,

    /// <summary>CR 702.18.</summary>
    Shroud,
}

/// <summary>"You have hexproof." and "You have shroud.": the source's controller has the keyword while the source has
/// this ability (CR 109.5, 611.3a, 702.11c, 702.18a).</summary>
public sealed record PlayerKeywordDef(PlayerKeyword Given) : FrameDef
{
    internal string PrintedText() => Given == PlayerKeyword.Hexproof ? "You have hexproof." : "You have shroud.";

    internal override string SourceIn(DefinitionSourceWriter writer) => $"new PlayerKeywordDef(PlayerKeyword.{Given})";

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new FrameBuildContext.StaticAbility(), (source, _) => () =>
        {
            if ((source.Controller ?? source.Owner) is not { } player) return static () => { };
            var token = new object();
            using var standing = StandingSource.Of(source);
            if (Given == PlayerKeyword.Hexproof)
            {
                PlayerStaticAbilities.AddHexproof(token, player);
                return () => PlayerStaticAbilities.RemoveHexproof(token);
            }
            PlayerStaticAbilities.AddShroud(token, player);
            return () => PlayerStaticAbilities.RemoveShroud(token);
        });
}
