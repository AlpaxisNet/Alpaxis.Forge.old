using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Particles;

namespace Alpaxis.Forge.UI.Drawing;

public sealed partial class ParticleRenderer
{

	/// <summary>One unrotated additive sprite waiting to be painted.</summary>
	private readonly record struct Sprite(uint[] Texels, int Width, int Height, double Cy, double Zx, double Zy, RectI Area, Pair[] Columns, int Start);

	/// <summary>One particle waiting to be painted: the rows it covers and the painting of any range of them.</summary>
	private readonly record struct Job(int From, int To, Action<int, int, Scratch> Run, int Width);

	/// <summary>The buffers one painting worker reuses between sprites.</summary>
	private sealed class Scratch
	{
		public List<Pair> Columns { get; } = [];

		public uint[] Line { get; set; } = [];
	}

	/// <summary>Paints a system with its emitter coordinates starting at the given pixel and scaled by a factor.</summary>
	/// <param name="pixels">The premultiplied pixels of the picture, row by row.</param>
	/// <param name="width">The width of the picture.</param>
	/// <param name="height">The height of the picture.</param>
	/// <param name="system">The system to paint.</param>
	/// <param name="originX">The pixel column of the emitter.</param>
	/// <param name="originY">The pixel row of the emitter.</param>
	/// <param name="view">How many pixels a pixel of the effect covers.</param>
	public void Draw(byte[] pixels, int width, int height, ParticleSystem system, double originX, double originY, double view)
	{
		var jobs = new List<Job>();
		system.Each((pt, single) => Paint(pixels, width, height, pt, single, originX, originY, view, jobs));
		RunJobs(width, height, jobs);
	}

	private void Paint(byte[] pixels, int w, int h, Particle pt, bool single, double originX, double originY, double view, List<Job> jobs)
	{
		double Unit(double v) => single ? (byte)(int)Math.Round(Math.Max(0, v) * 255, MidpointRounding.AwayFromZero) / 255.0 : Clamp01(v);
		var alpha = Unit(pt.CurAlpha);
		double zx = pt.CurZoom * pt.StretchX * view, zy = pt.CurZoom * pt.StretchY * view;
		if (pt.CurZoom <= 0 || pt.CurAlpha <= 0 || alpha <= 0 || zx == 0 || zy == 0)
			return;
		var smooth = Enlarged(zx, zy);
		double red = Unit(pt.CurRed), green = Unit(pt.CurGreen), blue = Unit(pt.CurBlue);
		var cx = originX + pt.X * 16 * view;
		var cy = originY + (pt.Y - pt.Z) * 16 * view;
		var angle = -pt.CurRotation;
		double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
		Func<double, double, uint>? sample = null;
		Texture? tex = null;
		Func<Texture>? makeTexture = null;
		var solid = (uint)((byte)(255 * red) | (byte)(255 * green) << 8 | (byte)(255 * blue) << 16 | 255u << 24);
		var shadowed = false;

		void Place(double left, double top, double width, double height, double centerX, double centerY)
		{
			if (pt.OwnCenter)
			{
				centerX = pt.Center[0];
				centerY = pt.Center[1];
			}
			x0 = left - centerX;
			y0 = top - centerY;
			x1 = x0 + width;
			y1 = y0 + height;
			angle = pt.CurRotation;
			cx += centerX * view;
			cy += centerY * view;
		}

		if (pt.Ani != "")
		{
			var (frame, key) = GaniAt(pt.Ani, pt.Dir, pt.Age);
			if (frame.Image is null)
				return;
			Place(frame.Box.Min.X, frame.Box.Min.Y, frame.Image.Width, frame.Image.Height, 24, 24);
			var framed = frame.Image;
			makeTexture = () => Tinted(new Source(framed, framed.Bounds), key, red, green, blue, 1);
		}
		else if (FindImage(pt.Image) is { } image)
		{
			var name = pt.Image;
			var source = new Source(image, image.Bounds);
			if (pt.Part[2] > 0 && pt.Part[3] > 0)
			{
				var whole = image.Bounds;
				var area = RectI.From(pt.Part[0], pt.Part[1], pt.Part[0] + pt.Part[2], pt.Part[1] + pt.Part[3]).Add(whole.Min).Intersect(whole);
				if (area.IsEmpty)
					return;
				source = new Source(image, area);
				name = $"{name}|{area.Min.X},{area.Min.Y},{area.Max.X},{area.Max.Y}";
			}
			Place(0, 0, source.Width, source.Height, source.Width / 2.0, source.Height / 2.0);
			if (pt.Image.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
			{
				var captured = source;
				uint At(int x, int y) => Packed(captured, x, y, red, green, blue);
				var (left, top) = (x0, y0);
				sample = (u, v) => Sample(u - left, v - top, captured.Width, captured.Height, smooth, At);
			}
			else
			{
				var kept = source;
				makeTexture = () => Tinted(kept, name, red, green, blue, 1);
			}
		}
		else if (pt.Polygon is { Length: >= 6 } polygon)
		{
			for (var i = 0; i + 1 < polygon.Length; i += 2)
			{
				x0 = Math.Min(x0, polygon[i] * 16);
				y0 = Math.Min(y0, polygon[i + 1] * 16);
				x1 = Math.Max(x1, polygon[i] * 16);
				y1 = Math.Max(y1, polygon[i + 1] * 16);
			}
			sample = (u, v) => InsidePolygon(polygon, u, v) ? solid : 0;
		}
		else if (pt.Text != "")
		{
			if (_textMask(pt) is not { } mask)
				return;
			double width = mask.Width, height = mask.Height;
			double partX = pt.Part[0], partY = pt.Part[1], partW = pt.Part[2], partH = pt.Part[3];
			double textX = 0, textY = 0, pivotX = 0, pivotY = 0;
			var boxed = partW > 0 && partH > 0;
			if (pt.OwnCenter)
			{
				pivotX = pt.Center[0];
				pivotY = pt.Center[1];
				textX = -pivotX;
				textY = -pivotY;
			}
			else if (pt.Style.Contains('c', StringComparison.Ordinal))
			{
				textX = -width / 2;
				if (boxed)
				{
					pivotX = partW / 2;
					pivotY = partH / 2;
					textY = -height / 2;
				}
			}
			else if (pt.Style.Contains('r', StringComparison.Ordinal))
			{
				textX = -width;
				if (boxed)
					pivotX = partW;
			}
			cx += (pivotX - partX) * view;
			cy += (pivotY - partY) * view;
			double shiftX = 1, shiftY = 1;
			double[] tint = [0, 0, 0, 1];
			if (pt.CustomShadow)
			{
				shiftX = pt.Shift[0];
				shiftY = pt.Shift[1];
				tint = pt.Tint;
			}
			if (!pt.Shadow)
			{
				shiftX = 0;
				shiftY = 0;
			}
			shadowed = pt.Shadow;
			x0 = textX + Math.Min(0, shiftX);
			y0 = textY + Math.Min(0, shiftY);
			x1 = textX + width + Math.Max(0, shiftX);
			y1 = textY + height + Math.Max(0, shiftY);
			double Coverage(double u, double v) => mask.At((int)Math.Floor(u), (int)Math.Floor(v)).A;
			var (originTextX, originTextY, sx, sy, shade, glow) = (textX, textY, shiftX, shiftY, tint, shadowed);
			sample = (u, v) =>
			{
				u -= originTextX;
				v -= originTextY;
				var a = Coverage(u, v);
				double r = a * red, g = a * green, b = a * blue, under = 0;
				if (glow)
					under = Coverage(u - sx, v - sy) * Clamp01(shade[3]) * (1 - a / 255);
				return (uint)((byte)(int)(r + under * Clamp01(shade[0])) | (byte)(int)(g + under * Clamp01(shade[1])) << 8 | (byte)(int)(b + under * Clamp01(shade[2])) << 16 | (byte)(int)(a + under) << 24);
			};
		}
		else
		{
			return;
		}

		double cosA = Math.Cos(angle), sinA = Math.Sin(angle);
		double left2 = double.PositiveInfinity, top2 = double.PositiveInfinity, right2 = double.NegativeInfinity, bottom2 = double.NegativeInfinity;
		foreach (var (cornerX, cornerY) in new[] { (x0, y0), (x1, y0), (x0, y1), (x1, y1) })
		{
			double sx = cornerX * zx, sy = cornerY * zy;
			double px = cx + sx * cosA - sy * sinA, py = cy + sx * sinA + sy * cosA;
			left2 = Math.Min(left2, px);
			top2 = Math.Min(top2, py);
			right2 = Math.Max(right2, px);
			bottom2 = Math.Max(bottom2, py);
		}
		var scale = (uint)Math.Round(alpha * 255, MidpointRounding.AwayFromZero);
		var additive = !shadowed && ((pt.Mode > 0 && pt.Mode < 1) || pt.Mode == 3 || (pt.Mode == 0 && pt.CurAlpha > 0));
		double ux = cosA / zx, uy = sinA / zx, vx = -sinA / zy, vy = cosA / zy;
		int first = Math.Max(0, (int)Math.Floor(left2)), last = Math.Min(w, (int)Math.Ceiling(right2));
		int from = Math.Max(0, (int)Math.Floor(top2)), to = Math.Min(h, (int)Math.Ceiling(bottom2));
		if (first >= last || from >= to)
			return;
		if (makeTexture is not null)
			tex = makeTexture();
		var over = !additive && !shadowed && pt.Mode != 2;
		if ((additive || over) && tex is not null && angle == 0 && x0 == -x1 && y0 == -y1)
		{
			var columns = new List<Pair>();
			var start = 0;
			for (var x = first; x < last; x++)
			{
				var u = (x + 0.5 - cx) / zx;
				if (u < -tex.Width / 2.0 || u >= tex.Width / 2.0)
					continue;
				if (columns.Count == 0)
					start = x;
				columns.Add(Axis(u + tex.Width / 2.0, tex.Width, smooth));
			}
			var added = new Sprite(Texels(tex, scale), tex.Width, tex.Height, cy, zx, zy, RectI.From(first, from, last, to), [.. columns], start);
			jobs.Add(new Job(from, to, (top, bottom, scratch) => AddSprite(pixels, w, added, top, bottom, scratch, over), last - first));
			return;
		}
		if ((additive || over) && tex is not null)
		{
			var scaled = Texels(tex, scale);
			int tw = tex.Width, th = tex.Height;
			bool bilinear = smooth, add = additive;
			double bx0 = x0, by0 = y0, bx1 = x1, by1 = y1;
			jobs.Add(new Job(from, to, (top, bottom, _) => RotatedRows(pixels, w, scaled, tw, th, cx, cy, ux, uy, vx, vy, bx0, by0, bx1, by1, first, last, bilinear, add, top, bottom), last - first));
			return;
		}
		var texWords = tex?.Words;
		var texWidth = tex?.Width ?? 0;
		var texHeight = tex?.Height ?? 0;
		void Rows(int rowFrom, int rowTo)
		{
		var words = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
		for (var y = rowFrom; y < rowTo; y++)
		{
			var dy = y + 0.5 - cy;
			double rowU = dy * uy, rowV = dy * vy;
			double lo = first - cx, hi = last - cx;
			Narrow(ref lo, ref hi, rowU, ux, x0, x1);
			Narrow(ref lo, ref hi, rowV, vx, y0, y1);
			int xFrom = Math.Max(first, (int)Math.Floor(lo + cx) - 1), xTo = Math.Min(last, (int)Math.Ceiling(hi + cx) + 1);
			for (var x = xFrom; x < xTo; x++)
			{
				var dx = x + 0.5 - cx;
				double u = dx * ux + rowU, v = dx * vx + rowV;
				if (u < x0 || u >= x1 || v < y0 || v >= y1)
					continue;
				var offset = (y * w + x) * 4;
				if (additive && words[y * w + x] == uint.MaxValue)
					continue;
				uint packed;
				if (texWords is null)
					packed = sample!(u, v);
				else if (smooth)
				{
					double fu = u - x0 - 0.5, fv = v - y0 - 0.5;
					int iu = (int)Math.Floor(fu), iv = (int)Math.Floor(fv);
					uint tu = (uint)((fu - iu) * 256), tv = (uint)((fv - iv) * 256);
					int ua = Math.Max(0, Math.Min(iu, texWidth - 1)), ub = Math.Max(0, Math.Min(iu + 1, texWidth - 1));
					int va = Math.Max(0, Math.Min(iv, texHeight - 1)) * texWidth, vb = Math.Max(0, Math.Min(iv + 1, texHeight - 1)) * texWidth;
					packed = Lerp(Lerp(texWords[va + ua], texWords[va + ub], tu), Lerp(texWords[vb + ua], texWords[vb + ub], tu), tv);
				}
				else
					packed = texWords[Math.Min((int)(v - y0), texHeight - 1) * texWidth + Math.Min((int)(u - x0), texWidth - 1)];
				var a8 = packed >> 24;
				if (a8 == 0)
					continue;
				uint r = (packed & 0xff) * scale / 255, g = (packed >> 8 & 0xff) * scale / 255, b = (packed >> 16 & 0xff) * scale / 255, a = a8 * scale / 255;
				var dst = pixels.AsSpan(offset, 4);
				if (additive)
				{
					dst[0] = (byte)Math.Min(dst[0] + r, 255);
					dst[1] = (byte)Math.Min(dst[1] + g, 255);
					dst[2] = (byte)Math.Min(dst[2] + b, 255);
					dst[3] = (byte)Math.Min(dst[3] + a, 255);
				}
				else
				{
					BlendPixel(dst, r, g, b, a, pt.Mode);
				}
			}
		}
		}
		jobs.Add(new Job(from, to, (top, bottom, _) => Rows(top, bottom), last - first));
	}

	/// <summary>Paints the rows of a rotated or off-centre picture with packed blending, stepping the texture position along each row.</summary>
	private static void RotatedRows(byte[] pixels, int w, uint[] texels, int tw, int th, double cx, double cy, double ux, double uy, double vx, double vy, double x0, double y0, double x1, double y1, int first, int last, bool smooth, bool additive, int rowFrom, int rowTo)
	{
		var words = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
		int stepU = (int)Math.Round(ux * 65536), stepV = (int)Math.Round(vx * 65536), limitU = tw << 16, limitV = th << 16;
		for (var y = rowFrom; y < rowTo; y++)
		{
			var dy = y + 0.5 - cy;
			double rowU = dy * uy, rowV = dy * vy;
			double lo = first - cx, hi = last - cx;
			Narrow(ref lo, ref hi, rowU, ux, x0, x1);
			Narrow(ref lo, ref hi, rowV, vx, y0, y1);
			int xFrom = Math.Max(first, (int)Math.Floor(lo + cx) - 1), xTo = Math.Min(last, (int)Math.Ceiling(hi + cx) + 1);
			if (xFrom >= xTo)
				continue;
			var row = words.Slice(y * w, w);
			var dx = xFrom + 0.5 - cx;
			int fu = (int)((dx * ux + rowU - x0 - 0.5) * 65536), fv = (int)((dx * vx + rowV - y0 - 0.5) * 65536);
			for (var x = xFrom; x < xTo; x++, fu += stepU, fv += stepV)
			{
				if ((uint)(fu + 32768) >= (uint)limitU || (uint)(fv + 32768) >= (uint)limitV)
					continue;
				var d = row[x];
				if (additive && d == uint.MaxValue)
					continue;
				uint s;
				if (smooth)
				{
					int iu = fu >> 16, iv = fv >> 16, ub = Math.Min(iu + 1, tw - 1), vb = Math.Min(iv + 1, th - 1) * tw;
					uint tu = (uint)(fu >> 8 & 255), tv = (uint)(fv >> 8 & 255);
					iu = Math.Max(iu, 0);
					var va = Math.Max(iv, 0) * tw;
					s = Lerp(Lerp(texels[va + iu], texels[va + ub], tu), Lerp(texels[vb + iu], texels[vb + ub], tu), tv);
				}
				else
				{
					s = texels[(fv + 32768 >> 16) * tw + (fu + 32768 >> 16)];
				}
				if (s >> 24 == 0)
					continue;
				if (!additive)
					d = Attenuate(d, 255 - (s >> 24));
				var sum = ((d & 0x7f7f7f7f) + (s & 0x7f7f7f7f)) ^ ((d ^ s) & 0x80808080);
				var over = ((d & s) | ((d | s) & ~sum)) & 0x80808080;
				row[x] = sum | ((over >> 7) * 0xff);
			}
		}
	}

	private static void Narrow(ref double lo, ref double hi, double rowBase, double step, double min, double max)
	{
		if (Math.Abs(step) < 1e-12)
		{
			if (rowBase < min || rowBase >= max)
				hi = lo;
			return;
		}
		double a = (min - rowBase) / step, b = (max - rowBase) / step;
		lo = Math.Max(lo, Math.Min(a, b));
		hi = Math.Min(hi, Math.Max(a, b));
	}

	/// <summary>Paints the particles in order, sharing horizontal bands of the picture between processors when there is enough to cover.</summary>
	private static void RunJobs(int width, int height, List<Job> jobs)
	{
		long covered = 0;
		foreach (var job in jobs)
			covered += (long)(job.To - job.From) * width;
		var workers = Environment.ProcessorCount;
		if (workers < 2 || covered < 1 << 19)
		{
			var scratch = new Scratch();
			foreach (var job in jobs)
				job.Run(job.From, job.To, scratch);
			return;
		}
		var rise = new long[height + 1];
		foreach (var job in jobs)
		{
			rise[job.From] += job.Width;
			rise[job.To] -= job.Width;
		}
		var rows = new long[height];
		long running = 0, total = 0;
		for (var row = 0; row < height; row++)
		{
			running += rise[row];
			total += rows[row] = running + 64;
		}
		var bands = Math.Min(height, workers * 3);
		var edges = new int[bands + 1];
		long seen = 0;
		for (int row = 0, band = 1; row < height && band < bands; row++)
		{
			seen += rows[row];
			if (seen * bands >= total * band)
				edges[band++] = row + 1;
		}
		for (var band = 1; band <= bands; band++)
			edges[band] = band == bands ? height : Math.Max(edges[band], edges[band - 1]);
		Parallel.For(0, bands, new ParallelOptions { MaxDegreeOfParallelism = workers }, band =>
		{
			var scratch = new Scratch();
			int top = edges[band], bottom = edges[band + 1];
			foreach (var job in jobs)
			{
				int rowFrom = Math.Max(top, job.From), rowTo = Math.Min(bottom, job.To);
				if (rowFrom < rowTo)
					job.Run(rowFrom, rowTo, scratch);
			}
		});
	}

	/// <summary>Scales all four channels of a packed pixel by keep out of 255, rounding down like the per-channel division.</summary>
	private static uint Attenuate(uint d, uint keep)
	{
		var low = (d & 0x00ff00ff) * keep;
		var high = (d >> 8 & 0x00ff00ff) * keep;
		low = (low + 0x00010001 + (low >> 8 & 0x00ff00ff) >> 8) & 0x00ff00ff;
		high = (high + 0x00010001 + (high >> 8 & 0x00ff00ff) >> 8) & 0x00ff00ff;
		return low | high << 8;
	}

	/// <summary>Additively paints the rows of a sprite between top and bottom, adding all four channels of a pixel at once with saturation.</summary>
	private static void AddSprite(byte[] pixels, int width, Sprite sprite, int top, int bottom, Scratch scratch, bool normal)
	{
		int from = Math.Max(top, sprite.Area.Min.Y), to = Math.Min(bottom, sprite.Area.Max.Y);
		if (from >= to)
			return;
		int sizeX = sprite.Width, sizeY = sprite.Height;
		double zy = sprite.Zy;
		double halfH = sizeY / 2.0;
		var start = sprite.Start;
		var smooth = Enlarged(sprite.Zx, zy);
		var columns = sprite.Columns;
		if (columns.Length == 0)
			return;
		if (scratch.Line.Length < sizeX)
			scratch.Line = new uint[sizeX];
		var line = scratch.Line;
		var held = new Pair(-1, -1, 0);
		int left = Math.Min(columns[0].I, columns[^1].I), right = Math.Max(columns[0].J, columns[^1].J);
		var words = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
		for (var y = from; y < to; y++)
		{
			var v = (y + 0.5 - sprite.Cy) / zy;
			if (v < -halfH || v >= halfH)
				continue;
			var at = Axis(v + halfH, sizeY, smooth);
			ReadOnlySpan<uint> source = sprite.Texels.AsSpan(at.I * sizeX, sizeX);
			if (smooth)
			{
				if (at != held)
				{
					var lower = sprite.Texels.AsSpan(at.J * sizeX, sizeX);
					for (var x = left; x <= right; x++)
						line[x] = Lerp(source[x], lower[x], at.T);
					held = at;
				}
				source = line.AsSpan(0, sizeX);
			}
			var row = words.Slice(y * width + start, columns.Length);
			for (var i = 0; i < columns.Length; i++)
			{
				var column = columns[i];
				var d = row[i];
				if (!normal && d == 0xffffffff)
					continue;
				var s = source[column.I];
				if (smooth)
					s = Lerp(s, source[column.J], column.T);
				if (s == 0)
					continue;
				if (normal)
					d = Attenuate(d, 255 - (s >> 24));
				var sum = ((d & 0x7f7f7f7f) + (s & 0x7f7f7f7f)) ^ ((d ^ s) & 0x80808080);
				var over = ((d & s) | ((d | s) & ~sum)) & 0x80808080;
				row[i] = sum | ((over >> 7) * 0xff);
			}
		}
	}
}
