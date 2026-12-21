using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>Which player a right click opens the profile of.</summary>
public static class ProfileHit
{
    /// <summary>The player under a place of the level, oneself first: half a tile to two and a half right of the player's x and three tiles down from its y (original 0x519E38).</summary>
    public static OnlinePlayer? Under((double X, double Y) at, OnlinePlayer self, IEnumerable<OnlinePlayer> others) => others.Prepend(self).FirstOrDefault(player => at.X >= player.X + 0.5 && at.X < player.X + 2.5 && at.Y >= player.Y && at.Y < player.Y + 3);
}
