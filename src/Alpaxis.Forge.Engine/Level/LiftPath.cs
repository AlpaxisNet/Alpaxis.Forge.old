using System;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>Where a thing being picked up is drawn (original 0x568EB0).</summary>
public static class LiftPath
{
    private static readonly double[] Rise = { 0.0, 0.9, 1.5, 1.8, 2.0 };

    /// <summary>Its place from the player's, in tiles, for the facing and the lift's step from 0 to 4.</summary>
    public static (double X, double Y) Offset(int direction, int step)
    {
        step = Math.Clamp(step, 0, 4);
        return (direction & 3) switch { 0 => (0.5, -1.0), 1 => (0.5 - Rise[4 - step], 1.0 - Rise[step]), 2 => (0.5, 1.0 + Rise[4 - step]), _ => (0.5 + Rise[4 - step], 1.0 - Rise[step]) };
    }
}
