using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MinWindowWidth = 760;
	private const int MinWindowHeight = 520;

	/// <summary>Lets the edges and corners of the window be dragged to resize it.</summary>
	private void HandleResize(UiContext c, RectI window)
	{
		if (!Host.CanResize)
			return;
		const int edge = 4;
		const int corner = 12;
		(string Id, RectI Rect, PointerCursor Cursor, int Dw, int Dh)[] zones =
		[
			("rzL", RectI.From(window.Min.X, window.Min.Y + corner, window.Min.X + edge, window.Max.Y - corner), PointerCursor.ColResize, -1, 0),
			("rzR", RectI.From(window.Max.X - edge, window.Min.Y + corner, window.Max.X, window.Max.Y - corner), PointerCursor.ColResize, 1, 0),
			("rzT", RectI.From(window.Min.X + corner, window.Min.Y, window.Max.X - corner, window.Min.Y + edge), PointerCursor.RowResize, 0, -1),
			("rzB", RectI.From(window.Min.X + corner, window.Max.Y - edge, window.Max.X - corner, window.Max.Y), PointerCursor.RowResize, 0, 1),
			("rzTL", RectI.From(window.Min.X, window.Min.Y, window.Min.X + corner, window.Min.Y + corner), PointerCursor.ResizeNwse, -1, -1),
			("rzTR", RectI.From(window.Max.X - corner, window.Min.Y, window.Max.X, window.Min.Y + corner), PointerCursor.ResizeNesw, 1, -1),
			("rzBL", RectI.From(window.Min.X, window.Max.Y - corner, window.Min.X + corner, window.Max.Y), PointerCursor.ResizeNesw, -1, 1),
			("rzBR", RectI.From(window.Max.X - corner, window.Max.Y - corner, window.Max.X, window.Max.Y), PointerCursor.ResizeNwse, 1, 1),
		];
		foreach (var (id, rect, cursor, dw, dh) in zones)
		{
			var info = Area(id).Update(c.Frame, rect, cursor);
			if (!info.Dragging)
				continue;
			var deltaW = info.DragDelta.X * dw;
			var deltaH = info.DragDelta.Y * dh;
			if (deltaW == 0 && deltaH == 0)
				continue;
			Host.ResizeWindow(System.Math.Max(MinWindowWidth, _winW + deltaW), System.Math.Max(MinWindowHeight, _winH + deltaH));
		}
	}
}
