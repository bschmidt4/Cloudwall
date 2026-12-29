using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>What one would tell someone about an island in a few words, worked out without building it. No two islands that are there at the same time should be the same in these.</summary>
/// <param name="What">For places without buildings: what one sees there, or which puzzle its vault has.</param>
public sealed record IslandTraits(IslandTheme Theme, IslandLook Look, IslandFolk? Folk, string What = "", Biome Ground = default, string Shade = "")
{
    public static IslandTraits Of(uint seed, float radius)
    {
        var theme = IslandShape.ThemeOf(seed, radius);
        if (theme == IslandTheme.Vault)
            return new(theme, default, null, $"{new IslandShape(seed, radius).Puzzle}");
        if (theme == IslandTheme.Wild)
        {
            var nature = IslandShape.NatureOf(seed, radius);
            return new(theme, default, null, nature.About.Split('.')[0], nature.Ground, nature.Shade);
        }
        return new(theme, Town.LookOf(theme, seed), Town.FolkOf(theme, seed, IslandShape.IsEarly(radius)));
    }

    /// <summary>Whether it is unlike all others.</summary>
    /// <param name="strictness">0: there is no other place of its kind, and no wild one that is described the same way. 1: nor do others behave like its people, or lie on such ground. 2: nor does any other look like it.</param>
    public bool Differs(IEnumerable<IslandTraits> others, int strictness)
    {
        foreach (var o in others)
        {
            if (o.Theme == Theme && o.What == What)
                return false;
            if (strictness > 0 && (Folk != null && o.Folk == Folk || Theme == IslandTheme.Wild && o.Theme == Theme && o.Ground == Ground))
                return false;
            if (strictness > 1 && (Folk != null && o.Folk != null && o.Look == Look || Shade.Length > 0 && o.Shade == Shade))
                return false;
        }
        return true;
    }
}
