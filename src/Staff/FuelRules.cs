namespace Pacific2027.Staff;

/// <summary>When a ship group must turn for port to reach it before its tanks are dry. No game types, so it is tested offline.</summary>
public static class FuelRules
{
    /// <summary>Kept in hand on arrival, as a share of full tanks.</summary>
    public const double Reserve = 0.1;
    /// <summary>The way round land is longer than the straight line.</summary>
    public const double Detour = 1.3;

    /// <summary>In port: may the group sail again? Full tanks and magazines, or a day of waiting for weapons, or two for a port short of fuel.</summary>
    public static bool MaySail(double fuel, bool full, double worstDamage, double hoursInPort) =>
        worstDamage <= 0.3 && hoursInPort >= 2 && (full || fuel >= 0.95 && hoursInPort >= 24 || fuel >= 0.6 && hoursInPort >= 48);

    /// <summary>What an oiler gives a dry ship: enough for the nearest port, with the reserve and a little over.</summary>
    public static double Rescue(double fullNm, double portNm) => fullNm <= 0 ? 1 : System.Math.Min(1, portNm * Detour / fullNm + Reserve + 0.05);

    public enum Trip { Fine, NoWayBack, RunsDry }

    /// <summary>Does the fuel last for an order?</summary>
    /// <param name="fuelNm">How far the fuel lasts.</param>
    /// <param name="wayNm">The way ordered.</param>
    /// <param name="portNm">From its end to the nearest port of ours (0: it ends in one).</param>
    public static Trip Judge(double fuelNm, double wayNm, double portNm) =>
        wayNm >= fuelNm ? Trip.RunsDry : wayNm + portNm * Detour > fuelNm ? Trip.NoWayBack : Trip.Fine;

    /// <param name="fuel">Fuel left, 0 to 1.</param>
    /// <param name="fullNm">How far full tanks last at the speed set.</param>
    /// <param name="portNm">Straight line to the nearest port that can refuel it.</param>
    public static bool MustTurn(double fuel, double fullNm, double portNm) =>
        fullNm > 0 && !double.IsInfinity(fullNm) && (fuel <= Reserve || (fuel - Reserve) * fullNm <= portNm * Detour);
}
