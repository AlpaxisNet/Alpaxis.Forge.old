using System;
using System.Collections.Generic;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Gani;

/// <summary>Draws frames of animations into pictures.</summary>
/// <param name="assets">Where the sprite images come from.</param>
public sealed class GaniRenderer(AssetCatalog assets)
{
	/// <summary>The picture a sprite takes its pixels from, or null when it has none.</summary>
	public PixelImage? ImageFor(Animation animation, Sprite? sprite)
	{
		foreach (var path in animation.ImagePaths(sprite))
			if (assets.Image(path) is { } picture)
				return picture;
		return null;
	}

	/// <summary>Composites one frame direction into a picture and returns the animation-space box the picture covers; pieces of the sprite types in skip are left out.</summary>
	public (PixelImage Image, RectI Box) RenderFrame(Animation animation, int frame, int direction, int zoom, IReadOnlyDictionary<string, bool>? skip = null)
	{
		if (animation.Frames.Count == 0)
			return (new PixelImage(1, 1, new byte[4], true), default);
		if (frame < 0 || frame >= animation.Frames.Count)
			frame = 0;
		if (direction < 0 || direction > 3)
			direction = 2;
		if (zoom < 1)
			zoom = 1;
		var items = new List<Placed>();
		var box = default(RectI);
		void AddItem(Placed item)
		{
			items.Add(item);
			var sprite = item.Sprite;
			var piece = item.Piece;
			var (spriteZoom, scaleX, scaleY) = sprite.Scale();
			if (sprite.Rotation == 0 && scaleX == 1 && scaleY == 1 && spriteZoom == 1)
			{
				var rect = RectI.From(piece.XOffset, piece.YOffset, piece.XOffset + sprite.Width, piece.YOffset + sprite.Height);
				box = box.IsEmpty ? rect : box.Union(rect);
				return;
			}
			var centerX = piece.XOffset + sprite.Width * spriteZoom / 2;
			var centerY = piece.YOffset + sprite.Height * spriteZoom / 2;
			var halfWidth = sprite.Width * spriteZoom * scaleX / 2;
			var halfHeight = sprite.Height * spriteZoom * scaleY / 2;
			var angle = sprite.Rotation * Math.PI / 180;
			var cos = Math.Cos(angle);
			var sin = Math.Sin(angle);
			double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
			foreach (var (cornerX, cornerY) in new[] { (-halfWidth, -halfHeight), (halfWidth, -halfHeight), (halfWidth, halfHeight), (-halfWidth, halfHeight) })
			{
				var x = centerX + cornerX * cos - cornerY * sin;
				var y = centerY + cornerX * sin + cornerY * cos;
				minX = Math.Min(minX, x);
				minY = Math.Min(minY, y);
				maxX = Math.Max(maxX, x);
				maxY = Math.Max(maxY, y);
			}
			var area = RectI.From((int)Math.Floor(minX), (int)Math.Floor(minY), (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY));
			box = box.IsEmpty ? area : box.Union(area);
		}
		void AddPiece(Sprite parent, Placed drawn, Piece piece, double parentAngle)
		{
			var (parentZoom, parentScaleX, parentScaleY) = parent.Scale();
			var parentCenterX = piece.XOffset + parent.Width * parentZoom / 2;
			var parentCenterY = piece.YOffset + parent.Height * parentZoom / 2;
			var cos = Math.Cos(parentAngle);
			var sin = Math.Sin(parentAngle);
			var behind = Math.Max(0, Math.Min(parent.AttachBehind, parent.Attached.Count));
			for (var index = 0; index < parent.Attached.Count; index++)
			{
				var attach = parent.Attached[index];
				if (index == behind)
					AddItem(drawn);
				if (!animation.Sprites.TryGetValue(attach.Index, out var child))
					continue;
				var childImage = ImageFor(animation, child);
				if (childImage is null)
					continue;
				var (childZoom, _, _) = child.Scale();
				var relativeX = attach.Offset.X * parentScaleX + child.Width * childZoom / 2 - parent.Width * parentZoom / 2;
				var relativeY = attach.Offset.Y * parentScaleY + child.Height * childZoom / 2 - parent.Height * parentZoom / 2;
				var childCenterX = parentCenterX + relativeX * cos - relativeY * sin;
				var childCenterY = parentCenterY + relativeX * sin + relativeY * cos;
				var childPiece = new Piece { SpriteIndex = child.Index, XOffset = GoMath.RoundToInt(childCenterX - child.Width * childZoom / 2), YOffset = GoMath.RoundToInt(childCenterY - child.Height * childZoom / 2) };
				var copy = child.Clone();
				var childAngle = parentAngle * 180 / Math.PI + child.Rotation;
				copy.Rotation = childAngle;
				AddPiece(child, new Placed(childPiece, copy, childImage), childPiece, childAngle * Math.PI / 180);
			}
			if (behind == parent.Attached.Count)
				AddItem(drawn);
		}
		foreach (var piece in animation.Frames[frame].Dirs[direction])
		{
			var sprite = animation.ResolvePiece(piece);
			if (sprite is null || (skip is not null && skip.GetValueOrDefault(sprite.Type)))
				continue;
			var image = ImageFor(animation, sprite);
			if (image is null)
				continue;
			AddPiece(sprite, new Placed(piece, sprite, image), piece, sprite.Rotation * Math.PI / 180);
		}
		if (box.IsEmpty)
			return (new PixelImage(1, 1, new byte[4], true), box);
		var output = new PixelImage(box.Dx * zoom, box.Dy * zoom, new byte[box.Dx * zoom * box.Dy * zoom * 4], true);
		foreach (var item in items)
			DrawItem(output, item, box, zoom);
		return (output, box);
	}

	/// <summary>Composites one frame direction into a picture.</summary>
	public PixelImage RenderImage(Animation animation, int frame, int direction, int zoom) => RenderFrame(animation, frame, direction, zoom).Image;

	/// <summary>Makes an animated GIF of the animation, one picture per frame; null when the animation has no frames.</summary>
	public byte[]? EncodeGif(Animation animation, int zoom)
	{
		if (animation.Frames.Count == 0)
			return null;
		var palette = new Rgba[256];
		for (var index = 0; index < 256; index++)
			palette[index] = new Rgba((byte)index, (byte)(index * 7 % 256), (byte)(index * 13 % 256));
		var bounds = default(RectI);
		for (var index = 0; index < animation.Frames.Count; index++)
		{
			var picture = RenderImage(animation, index, 2, zoom);
			bounds = bounds.IsEmpty ? picture.Bounds : bounds.Union(picture.Bounds);
		}
		var frames = new List<(byte[] Indices, int Delay)>();
		for (var index = 0; index < animation.Frames.Count; index++)
		{
			var picture = RenderImage(animation, index, 2, zoom);
			var canvas = new PixelImage(bounds.Dx, bounds.Dy, new byte[bounds.Dx * bounds.Dy * 4], true);
			Compositor.DrawOver(canvas, picture.Bounds, picture, picture.Bounds.Min);
			var indices = new byte[bounds.Dx * bounds.Dy];
			for (var y = 0; y < bounds.Dy; y++)
				for (var x = 0; x < bounds.Dx; x++)
					indices[y * bounds.Dx + x] = (byte)NearestIndex(palette, canvas.At16(x, y));
			frames.Add((indices, Math.Max(2, animation.Frames[index].Duration / 10)));
		}
		return GifWriter.Write(bounds.Dx, bounds.Dy, palette, frames);
	}

	private static int NearestIndex(Rgba[] palette, (uint R, uint G, uint B, uint A) color)
	{
		static uint SquareDifference(uint x, uint y)
		{
			var difference = unchecked(x - y);
			return unchecked(difference * difference) >> 2;
		}
		var best = 0;
		var bestSum = uint.MaxValue;
		for (var index = 0; index < palette.Length; index++)
		{
			var entry = palette[index];
			uint red = (uint)(entry.R * 0x101), green = (uint)(entry.G * 0x101), blue = (uint)(entry.B * 0x101), alpha = 0xffff;
			var sum = unchecked(SquareDifference(color.R, red) + SquareDifference(color.G, green) + SquareDifference(color.B, blue) + SquareDifference(color.A, alpha));
			if (sum < bestSum)
			{
				if (sum == 0)
					return index;
				best = index;
				bestSum = sum;
			}
		}
		return best;
	}

	private void DrawItem(PixelImage output, Placed item, RectI box, int zoom)
	{
		var piece = item.Piece;
		var sprite = item.Sprite;
		var sourceImage = item.Image;
		var source = RectI.From(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Height + sprite.Top);
		var (spriteZoom, scaleX, scaleY) = sprite.Scale();
		var (kind, tint) = sprite.Effect();
		if (sprite.Rotation == 0 && scaleX == 1 && scaleY == 1 && spriteZoom == 1)
		{
			var destination = RectI.From((piece.XOffset - box.Min.X) * zoom, (piece.YOffset - box.Min.Y) * zoom, (piece.XOffset - box.Min.X + sprite.Width) * zoom, (piece.YOffset - box.Min.Y + sprite.Height) * zoom);
			if (kind != EffectKind.None)
			{
				for (var y = Math.Max(destination.Min.Y, 0); y < Math.Min(destination.Max.Y, output.Height); y++)
				{
					for (var x = Math.Max(destination.Min.X, 0); x < Math.Min(destination.Max.X, output.Width); x++)
					{
						var at = new PointI(source.Min.X + (x - destination.Min.X) / zoom, source.Min.Y + (y - destination.Min.Y) / zoom);
						if (at.In(sourceImage.Bounds))
							GaniEffects.Composite(output, x, y, sourceImage.At(at.X, at.Y), kind, tint);
					}
				}
			}
			else if (zoom == 1)
			{
				Compositor.DrawOver(output, destination, sourceImage, source.Min);
			}
			else
			{
				var scaled = new PixelImage(destination.Dx, destination.Dy, new byte[destination.Dx * destination.Dy * 4], true);
				for (var y = 0; y < destination.Dy; y++)
				{
					for (var x = 0; x < destination.Dx; x++)
					{
						var (red, green, blue, alpha) = sourceImage.At16(source.Min.X + x / zoom, source.Min.Y + y / zoom);
						var offset = (y * destination.Dx + x) * 4;
						scaled.Pixels[offset] = (byte)(red >> 8);
						scaled.Pixels[offset + 1] = (byte)(green >> 8);
						scaled.Pixels[offset + 2] = (byte)(blue >> 8);
						scaled.Pixels[offset + 3] = (byte)(alpha >> 8);
					}
				}
				Compositor.DrawOver(output, destination, scaled, new PointI(0, 0));
			}
			return;
		}
		var centerX = (piece.XOffset + sprite.Width / 2.0 - box.Min.X) * zoom;
		var centerY = (piece.YOffset + sprite.Height / 2.0 - box.Min.Y) * zoom;
		var halfWidth = sprite.Width * spriteZoom * scaleX * zoom / 2;
		var halfHeight = sprite.Height * spriteZoom * scaleY * zoom / 2;
		var angle = sprite.Rotation * Math.PI / 180;
		var cos = Math.Cos(angle);
		var sin = Math.Sin(angle);
		double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
		foreach (var (cornerX, cornerY) in new[] { (-halfWidth, -halfHeight), (halfWidth, -halfHeight), (halfWidth, halfHeight), (-halfWidth, halfHeight) })
		{
			var x = centerX + cornerX * cos - cornerY * sin;
			var y = centerY + cornerX * sin + cornerY * cos;
			minX = Math.Min(minX, x);
			minY = Math.Min(minY, y);
			maxX = Math.Max(maxX, x);
			maxY = Math.Max(maxY, y);
		}
		var area = RectI.From((int)Math.Floor(minX), (int)Math.Floor(minY), (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY)).Intersect(output.Bounds);
		for (var y = area.Min.Y; y < area.Max.Y; y++)
		{
			for (var x = area.Min.X; x < area.Max.X; x++)
			{
				var dx = x + 0.5 - centerX;
				var dy = y + 0.5 - centerY;
				var localX = (dx * cos + dy * sin) / (spriteZoom * scaleX * zoom);
				var localY = (-dx * sin + dy * cos) / (spriteZoom * scaleY * zoom);
				var px = sprite.Width / 2 + (int)Math.Floor(localX + 0.5);
				var py = sprite.Height / 2 + (int)Math.Floor(localY + 0.5);
				if (px < 0 || py < 0 || px >= sprite.Width || py >= sprite.Height)
					continue;
				var color = sourceImage.At(sprite.Left + px, sprite.Top + py);
				if (color.A == 0)
					continue;
				if (kind != EffectKind.None)
				{
					GaniEffects.Composite(output, x, y, color, kind, tint);
					continue;
				}
				var offset = (y * output.Width + x) * 4;
				var pixels = output.Pixels;
				if (color.A == 255)
				{
					pixels[offset] = color.R;
					pixels[offset + 1] = color.G;
					pixels[offset + 2] = color.B;
					pixels[offset + 3] = 255;
					continue;
				}
				uint alpha = color.A;
				var inverse = 255 - alpha;
				pixels[offset] = (byte)((color.R * alpha + pixels[offset] * inverse) / 255);
				pixels[offset + 1] = (byte)((color.G * alpha + pixels[offset + 1] * inverse) / 255);
				pixels[offset + 2] = (byte)((color.B * alpha + pixels[offset + 2] * inverse) / 255);
				pixels[offset + 3] = (byte)((alpha * 255 + pixels[offset + 3] * inverse) / 255);
			}
		}
	}

	private sealed record Placed(Piece Piece, Sprite Sprite, PixelImage Image);
}
