using System;
using System.Collections.Generic;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// We never really know how far an enemy's sensor reaches, so the enemy's circles on the battle map are estimates: each off by up to 15% either
/// way (our own are not touched). One error for each type of unit and kind of sensor, so sister ships agree and nothing flickers, and new ones for each
/// battle, so they can't be learned. Drawing only: what is really seen or heard is not touched.
/// </summary>
internal static class RangeGuess
{
    private const double Most = 0.15;
    private static readonly Random Dice = new Random(); // not the game's own dice
    private static readonly Dictionary<string, float> Errors = new Dictionary<string, float>();

    internal static float Radar(ObjectBase unit) => Of("radar|" + unit.getObjectIniName());
    internal static float Sonar(ObjectBase unit) => Of("sonar|" + unit.getObjectIniName());

    internal static float Of(string what)
    {
        if (!Errors.TryGetValue(what, out var e)) Errors[what] = e = (float)(1 - Most + 2 * Most * Dice.NextDouble());
        return e;
    }

    /// <summary>The battle is over: new errors for the next one.</summary>
    internal static void Forget() => Errors.Clear();
}
