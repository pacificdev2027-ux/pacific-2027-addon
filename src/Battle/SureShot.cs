namespace Pacific2027.Battle;

/// <summary>From how far to open fire at an aircraft that can turn and run. Independent of the game, so it can be tested offline.</summary>
internal static class SureShot
{
    /// <summary>
    /// <paramref name="noEscape"/>: the distance within which the target can't outrun the missile. <paramref name="max"/>: the
    /// farthest the game would fire. <paramref name="margin"/>: how much of the way between them to allow (0 = none, 1 = all).
    /// </summary>
    internal static float Range(float noEscape, float max, float margin)
    {
        if (max <= 0f || noEscape < 0f || noEscape >= max) return max; // not known, or no difference: the game's own range
        if (!(margin > 0f)) margin = 0f;
        if (margin > 1f) margin = 1f;
        return noEscape + (max - noEscape) * margin;
    }
}
