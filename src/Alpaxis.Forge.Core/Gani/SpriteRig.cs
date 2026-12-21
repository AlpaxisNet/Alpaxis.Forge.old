using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;

namespace Alpaxis.Forge.Gani;

/// <summary>The parts of a character that sprites are linked to; left and right are the character's own.</summary>
public enum Limb
{
	/// <summary>The hat.</summary>
	Hat,

	/// <summary>The head.</summary>
	Head,

	/// <summary>The body while standing.</summary>
	Body,

	/// <summary>The body while the left foot steps.</summary>
	LeftStep,

	/// <summary>The body while the right foot steps.</summary>
	RightStep,

	/// <summary>The left arm, or its upper half when a forearm is linked.</summary>
	LeftArm,

	/// <summary>The left forearm with the hand.</summary>
	LeftForearm,

	/// <summary>The right arm, or its upper half when a forearm is linked.</summary>
	RightArm,

	/// <summary>The right forearm with the hand.</summary>
	RightForearm,

	/// <summary>The left leg, or its upper half when a shin is linked.</summary>
	LeftLeg,

	/// <summary>The left shin with the foot.</summary>
	LeftShin,

	/// <summary>The right leg, or its upper half when a shin is linked.</summary>
	RightLeg,

	/// <summary>The right shin with the foot.</summary>
	RightShin,

	/// <summary>What the left hand holds.</summary>
	LeftItem,

	/// <summary>What the right hand holds.</summary>
	RightItem,

	/// <summary>The body while the person sits on the ground; arms show only when it follows the person.</summary>
	Sitting,

	/// <summary>The body while the person lies or supports themselves on the hands; arms show only when it follows the person.</summary>
	Lying,
}

/// <summary>The sprite a limb shows in one facing.</summary>
/// <param name="Sprite">The sprite's number, or -1 for none.</param>
/// <param name="Points">Where the drawn limb points, from its joint to its end, in degrees: 0 right, 90 down, 180 left, 270 up.</param>
/// <param name="X">How far the limb is moved to the right.</param>
/// <param name="Y">How far the limb is moved down.</param>
/// <param name="Front">Whether the limb is drawn over the body and the head.</param>
/// <param name="Rotate">How far the limb is turned besides, in degrees.</param>
/// <param name="Follows">Whether a limb that can turn follows the person; otherwise it stays as drawn.</param>
public sealed record LimbLink(int Sprite, int Points, int X, int Y, bool Front, int Rotate = 0, bool Follows = true);

/// <summary>A link and the pose from which it is in force.</summary>
/// <param name="Facing">The facing: up, left, down or right.</param>
/// <param name="Limb">The limb.</param>
/// <param name="From">The number of the pose.</param>
/// <param name="Link">The link.</param>
public sealed record LimbChange(int Facing, Limb Limb, int From, LimbLink Link);

/// <summary>Moves the whole sprites of a gani like a person in a video.</summary>
public sealed class SpriteRig
{
	private const double TorsoPixels = 14;
	private const int HipPixels = 6;
	private static readonly string[] Facings = ["up", "left", "down", "right"];

	/// <summary>The name of each limb, in the order of <see cref="Limb"/>.</summary>
	public static readonly string[] Names = ["Hat", "Head", "Body", "Left step", "Right step", "Left arm", "Left forearm", "Right arm", "Right forearm", "Left leg", "Left shin", "Right leg", "Right shin", "Left item", "Right item", "Sitting", "Lying"];

	private readonly GaniRenderer _renderer;
	private readonly bool _layered;
	private readonly SortedList<int, LimbLink>[,] _links = new SortedList<int, LimbLink>[4, Names.Length];
	private int[] _facings = [];
	private int[] _tilts = [];
	private readonly PointI[] _bodyAt = [new(8, 16), new(12, 16), new(8, 16), new(4, 16)];
	private readonly PointI[] _headAt = [new(8, 2), new(12, 2), new(8, 2), new(4, 2)];
	private readonly PointI[] _hatAt = [new(0, -16), new(4, -16), new(0, -16), new(-4, -16)];

	/// <summary>The gani with the sprites that can be linked.</summary>
	public Animation Source { get; }

	/// <summary>Whether a body is linked in every facing.</summary>
	public bool Ready => Enumerable.Range(0, 4).All(facing => this[facing, Limb.Body].Sprite >= 0);

	/// <summary>Links the sprites of a gani to the limbs as far as their type or their name tells.</summary>
	/// <param name="source">The gani the sprites come from.</param>
	/// <param name="renderer">What finds the pictures of the sprites.</param>
	public SpriteRig(Animation source, GaniRenderer renderer)
	{
		(Source, _renderer) = (source.Clone(), renderer);
		_layered = source.Sprites.Values.Any(sprite => sprite.Type == "BODY");
		for (var facing = 0; facing < 4; facing++)
		{
			foreach (var piece in source.Frames.Count == 0 ? [] : source.Frames[0].Dirs[source.SingleDir ? 0 : facing])
				if (source.ResolvePiece(piece) is { } placed && placed.Type switch { "BODY" => _bodyAt, "HEAD" => _headAt, "ATTR1" => _hatAt, _ => null } is { } places)
					places[facing] = new PointI(piece.XOffset, piece.YOffset);
			for (var limb = 0; limb < Names.Length; limb++)
				Reset(facing, (Limb)limb);
		}
	}

	/// <summary>The pose whose links are read and changed.</summary>
	public int Now { get; set; }

	/// <summary>The link of a limb in one facing that is in force in the pose <see cref="Now"/>.</summary>
	public LimbLink this[int facing, Limb limb]
	{
		get => _links[facing, (int)limb][Key(facing, limb)];
		set => _links[facing, (int)limb][Key(facing, limb)] = value;
	}

	/// <summary>The poses from which a limb has another link than at the start.</summary>
	public IEnumerable<int> Changes(int facing, Limb limb) => _links[facing, (int)limb].Keys.Where(from => from > 0);

	/// <summary>Whether a change of the limb starts in the pose <see cref="Now"/>.</summary>
	public bool ChangesNow(int facing, Limb limb) => Now > 0 && _links[facing, (int)limb].ContainsKey(Now);

	/// <summary>Lets a limb have another link from the pose <see cref="Now"/> on.</summary>
	public void AddChange(int facing, Limb limb) => _links[facing, (int)limb][Math.Max(0, Now)] = this[facing, limb];

	/// <summary>Moves a change of a limb to another pose; false when one starts there already.</summary>
	public bool MoveChange(int facing, Limb limb, int from, int to)
	{
		var links = _links[facing, (int)limb];
		if (from <= 0 || to <= 0 || links.ContainsKey(to) || !links.Remove(from, out var link))
			return false;
		links[to] = link;
		return true;
	}

	/// <summary>Takes away the change of a limb that is in force in the pose <see cref="Now"/>.</summary>
	public void RemoveChange(int facing, Limb limb)
	{
		if (Key(facing, limb) is > 0 and var from)
			_links[facing, (int)limb].Remove(from);
	}

	/// <summary>Moves all changes by a number of poses; the ones that fall before the start take effect at the start.</summary>
	public void ShiftChanges(int by) => Links = [.. Links.OrderBy(change => change.From).Select(change => change with { From = change.From == 0 ? 0 : Math.Max(0, change.From + by) })];

	/// <summary>Takes away all changes.</summary>
	public void ClearChanges() => Links = [.. Links.Where(change => change.From == 0)];

	/// <summary>All links with their changes.</summary>
	public IReadOnlyList<LimbChange> Links
	{
		get => [.. from facing in Enumerable.Range(0, 4) from limb in Enumerable.Range(0, Names.Length) from entry in _links[facing, limb] select new LimbChange(facing, (Limb)limb, entry.Key, entry.Value)];
		set
		{
			foreach (var change in value.Where(change => change.Facing is >= 0 and < 4 && (int)change.Limb >= 0 && (int)change.Limb < Names.Length && change.From >= 0))
			{
				if (change.From == 0)
					_links[change.Facing, (int)change.Limb] = [];
				_links[change.Facing, (int)change.Limb][change.From] = change.Link;
			}
		}
	}

	/// <summary>The facing of the person in a pose of the last animation that was made.</summary>
	public int FacingAt(int pose) => pose >= 0 && pose < _facings.Length ? _facings[pose] : 2;

	/// <summary>The degrees by which the body tilts in a pose of the last animation when it is drawn in a facing.</summary>
	public int TiltAt(int pose, int facing) => pose < 0 || pose >= _tilts.Length || (FacingAt(pose) + facing) % 2 != 0 ? 0 : _tilts[pose] * (FacingAt(pose) == facing ? 1 : -1);

	private int Key(int facing, Limb limb)
	{
		var keys = _links[facing, (int)limb].Keys;
		var index = keys.Count - 1;
		while (index > 0 && keys[index] > Now)
			index--;
		return keys[index];
	}

	/// <summary>Links a limb as it was at the start and takes away its changes.</summary>
	public void Reset(int facing, Limb limb) => _links[facing, (int)limb] = new SortedList<int, LimbLink> { [0] = Usual(limb, facing) };

	/// <summary>Whether a limb turns with the person instead of keeping upright.</summary>
	public static bool Turns(Limb limb) => limb is >= Limb.LeftArm and <= Limb.RightItem;

	/// <summary>Gives a facing the links of another one; the opposite facing gets them mirrored.</summary>
	/// <param name="links">The links as they were copied.</param>
	/// <param name="from">The facing they were copied from.</param>
	/// <param name="to">The facing that gets them.</param>
	public void Paste(IEnumerable<LimbChange> links, int from, int to)
	{
		var mirrored = Math.Abs(from - to) == 2;
		Links = [.. links.Where(change => change.Facing == from).OrderBy(change => change.From).Select(change =>
		{
			var (limb, link) = (change.Limb, change.Link with { Sprite = Twin(change.Link.Sprite, from, to) });
			if (mirrored)
				link = link with { X = -link.X, Rotate = -link.Rotate, Points = link.Points is 0 or 180 ? 180 - link.Points : link.Points, Front = Turns(limb) && limb < Limb.LeftItem && to is 0 or 2 ? !link.Front : link.Front };
			return change with { Facing = to, Limb = mirrored && to is 1 or 3 ? OtherSide(limb) : limb, Link = link };
		})];
	}

	private static Limb OtherSide(Limb limb) => limb switch { Limb.LeftArm => Limb.RightArm, Limb.RightArm => Limb.LeftArm, Limb.LeftForearm => Limb.RightForearm, Limb.RightForearm => Limb.LeftForearm, Limb.LeftLeg => Limb.RightLeg, Limb.RightLeg => Limb.LeftLeg, Limb.LeftShin => Limb.RightShin, Limb.RightShin => Limb.LeftShin, Limb.LeftItem => Limb.RightItem, Limb.RightItem => Limb.LeftItem, _ => limb };

	/// <summary>The sprite that shows the same in another facing, or the sprite itself when there is none.</summary>
	private int Twin(int number, int from, int to)
	{
		if (Source.Sprites.GetValueOrDefault(number) is not { } sprite)
			return number;
		var area = Rect(sprite);
		if (sprite.Type is "BODY" or "ATTR1" && area.Min.X == from * area.Dx)
			return Number(sprite.Type, area.Add(new PointI((to - from) * area.Dx, 0)), sprite.Comment.Replace(Facings[from], Facings[to], StringComparison.OrdinalIgnoreCase));
		if (sprite.Type == "HEAD" && area.Min.Y % (4 * area.Dy) == from * area.Dy)
			return Number(sprite.Type, area.Add(new PointI(0, (to - from) * area.Dy)), sprite.Comment.Replace(Facings[from], Facings[to], StringComparison.OrdinalIgnoreCase));
		return sprite.Comment.EndsWith(Facings[from], StringComparison.OrdinalIgnoreCase) && sprite.Comment[..^Facings[from].Length] + Facings[to] is var name && Source.Sprites.Values.FirstOrDefault(other => other.Rotation == 0 && other.Comment.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } twin ? twin.Index : number;
	}

	/// <summary>Adds a sprite that shows another part of the picture a sprite uses, and returns its number.</summary>
	public int Cut(Sprite sprite, RectI area)
	{
		var copy = sprite.Clone();
		(copy.Index, copy.Left, copy.Top, copy.Width, copy.Height, copy.Comment, copy.Attached) = (Source.Sprites.Keys.Max() + 1, area.Min.X, area.Min.Y, area.Dx, area.Dy, "own cut", []);
		Source.Sprites[copy.Index] = copy;
		Source.Order.Add(copy.Index);
		return copy.Index;
	}

	/// <summary>Makes the animation in which the sprites move like the person.</summary>
	/// <param name="poses">The person's points, one list per <see cref="MotionRig.FrameMilliseconds"/>.</param>
	/// <param name="options">What the animation does.</param>
	public Animation Animate(IReadOnlyList<PosePoint[]> poses, MotionOptions options)
	{
		MotionRig.RequirePerson(poses);
		poses = MotionLoop.Close(poses, options);
		var animation = new Animation { SingleDir = options.Turn, Loop = options.Loop, Defaults = new Dictionary<string, string>(Source.Defaults), DefaultOrder = [.. Source.DefaultOrder] };
		var numbers = new Dictionary<(int Sprite, RectI Area, int Turn), int>();
		var torso = MotionRig.TorsoLength(poses);
		var facings = _facings = FacingLine(poses, torso);
		_tilts = options.Bend ? TiltLine(poses, torso, facings, options.Smooth) : new int[poses.Count];
		var now = Now;
		var (moveX, moveY, drop, lean) = Moves(poses, torso, options);
		var low = LowLine(poses, torso, _tilts, options.Smooth);
		var steps = StepLine(poses, torso, facings, options.Smooth);
		var turns = new (int[] Straight, int[] Bent)[Names.Length];
		for (var limb = Limb.LeftArm; limb <= Limb.RightShin; limb++)
			turns[(int)limb] = Turned(limb, poses, torso, options.Smooth);
		foreach (var index in MotionRig.Used(poses.Count, options))
		{
			Now = index;
			var frame = new Frame { Duration = options.Milliseconds };
			var move = new PointI(moveX[index], moveY[index]);
			for (var direction = 0; direction < 4; direction++)
			{
				var facing = options.Turn ? facings[index] : direction;
				var behind = Math.Abs(facing - facings[index]) == 2;
				var tilt = TiltAt(index, facing);
				var straight = Math.Max(0, 1 - Math.Abs(tilt) / 45.0);
				var bend = new PointI((int)Math.Round((behind ? -lean[index] : lean[index]) * straight), (int)Math.Round(drop[index] * straight));
				int Seen(int turn) => behind ? 180 / MotionRig.StepDegrees - turn : turn;
				Place(animation, numbers, frame.Dirs[direction], facing, limb => (Seen(turns[(int)limb].Straight[index]), Seen(turns[(int)limb].Bent[index])), steps[index], move, bend, tilt, low[index]);
			}
			if (animation.Frames.LastOrDefault() is { } last && MotionRig.Same(last, frame))
				last.Duration += options.Milliseconds;
			else
				animation.Frames.Add(frame);
		}
		Now = now;
		return animation;
	}

	private void Place(Animation animation, Dictionary<(int, RectI, int), int> numbers, List<Piece> pieces, int facing, Func<Limb, (int Straight, int Bent)> turns, int step, PointI move, PointI bend, int tilt, Limb low)
	{
		var (tiltSin, tiltCos) = Math.SinCos(tilt * Math.PI / 180);
		var body = Drawn(facing, Limb.Body, _bodyAt[facing]);
		(double X, double Y) hip = ((body.Min.X + body.Max.X) / 2.0 - this[facing, Limb.Body].X, body.Max.Y - this[facing, Limb.Body].Y - HipPixels);
		var lift = 0.0;
		(double X, double Y) Tilted(double x, double y) => tilt == 0 ? (x, y) : (hip.X + (x - hip.X) * tiltCos - (y - hip.Y) * tiltSin, hip.Y + (x - hip.X) * tiltSin + (y - hip.Y) * tiltCos + lift);
		double Lowest(RectI box) => Tilted((box.Min.X + box.Max.X) / 2.0, (box.Min.Y + box.Max.Y) / 2.0).Y + (Math.Abs(tiltSin) * box.Dx + Math.Abs(tiltCos) * box.Dy) / 2;
		if (tilt != 0 && Area(facing, Limb.LeftLeg) is null && Area(facing, Limb.RightLeg) is null)
			lift = body.Max.Y - Math.Max(Lowest(body), Lowest(Drawn(facing, Limb.Head, _headAt[facing])));
		void Add(int sprite, RectI area, int turn, double centerX, double centerY)
		{
			if (!numbers.TryGetValue((sprite, area, turn), out var number))
			{
				numbers[(sprite, area, turn)] = number = numbers.Count;
				var copy = Source.Sprites[sprite].Clone();
				(copy.Index, copy.Left, copy.Top, copy.Width, copy.Height, copy.Rotation, copy.Attached) = (number, area.Min.X, area.Min.Y, area.Dx, area.Dy, copy.Rotation + turn, []);
				animation.Sprites[number] = copy;
				animation.Order.Add(number);
			}
			pieces.Add(new Piece { SpriteIndex = number, XOffset = (int)Math.Round(centerX - area.Dx / 2.0), YOffset = (int)Math.Round(centerY - area.Dy / 2.0) });
		}
		void Whole(Limb limb, PointI at)
		{
			var link = this[facing, limb];
			if (Source.Sprites.GetValueOrDefault(link.Sprite) is { } sprite)
			{
				var (x, y) = Tilted(at.X + link.X + sprite.Width / 2.0, at.Y + link.Y + sprite.Height / 2.0);
				Add(sprite.Index, Rect(sprite), (int)Math.IEEERemainder(link.Rotate + tilt, 360), x + move.X, y + move.Y);
			}
		}
		void Chain(Limb upper, Limb lower, Limb? item)
		{
			var start = pieces.Count;
			var (joint, root) = (Joint(facing, upper), this[facing, upper]);
			joint = Tilted(joint.X + root.X, joint.Y + root.Y);
			var bent = Area(facing, lower) is not null;
			foreach (var limb in item is { } held ? new[] { upper, lower, held } : [upper, lower])
			{
				var link = this[facing, limb];
				if (Area(facing, limb) is not { } area)
					continue;
				var (sin, cos) = Math.SinCos(link.Points * Math.PI / 180);
				var length = Math.Abs(cos) * area.Dx + Math.Abs(sin) * area.Dy;
				var reach = length / 2 - Math.Min(length, Math.Abs(sin) * area.Dx + Math.Abs(cos) * area.Dy) / 2;
				var turn = (link.Follows ? (limb == upper && bent ? turns(limb).Bent : turns(limb == item ? bent ? lower : upper : limb).Straight) * MotionRig.StepDegrees : link.Points + tilt) + link.Rotate;
				(sin, cos) = Math.SinCos(turn * Math.PI / 180);
				joint = (joint.X + (limb == upper ? 0 : link.X) + cos * reach, joint.Y + (limb == upper ? 0 : link.Y) + sin * reach);
				Add(link.Sprite, area, (int)Math.IEEERemainder(turn - link.Points, 360), joint.X + move.X, joint.Y + move.Y);
				joint = (joint.X + cos * reach, joint.Y + sin * reach);
				if (limb != item || link.Front)
					continue;
				var behind = pieces[^1];
				pieces.RemoveAt(pieces.Count - 1);
				pieces.Insert(start, behind);
			}
		}
		void Chains(bool front)
		{
			foreach (var (upper, lower, item) in new (Limb, Limb, Limb?)[] { (Limb.LeftLeg, Limb.LeftShin, null), (Limb.RightLeg, Limb.RightShin, null), (Limb.LeftArm, Limb.LeftForearm, Limb.LeftItem), (Limb.RightArm, Limb.RightForearm, Limb.RightItem) })
				if (this[facing, upper].Front == front)
					Chain(upper, lower, item);
		}
		if (low != Limb.Body && this[facing, low] is { Sprite: >= 0 } special)
		{
			if (special.Follows)
				Chains(false);
			Whole(low, _bodyAt[facing]);
			Whole(Limb.Head, low == Limb.Sitting ? _headAt[facing] : new PointI(_headAt[facing].X + bend.X, _headAt[facing].Y + bend.Y));
			Whole(Limb.Hat, low == Limb.Sitting ? _hatAt[facing] : new PointI(_hatAt[facing].X + bend.X, _hatAt[facing].Y + bend.Y));
			if (special.Follows)
				Chains(true);
			return;
		}
		Chains(false);
		var stepped = step < 0 ? Limb.LeftStep : Limb.RightStep;
		Whole(step != 0 && this[facing, stepped].Sprite >= 0 ? stepped : Limb.Body, _bodyAt[facing]);
		Whole(Limb.Head, new PointI(_headAt[facing].X + bend.X, _headAt[facing].Y + bend.Y));
		Whole(Limb.Hat, new PointI(_hatAt[facing].X + bend.X, _hatAt[facing].Y + bend.Y));
		Chains(true);
	}

	private static RectI Rect(Sprite sprite) => RectI.From(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height);

	/// <summary>The drawn part of a limb's sprite; a sprite with two separate halves gives each side its own half.</summary>
	private RectI? Area(int facing, Limb limb)
	{
		if (Source.Sprites.GetValueOrDefault(this[facing, limb].Sprite) is not { } sprite || _renderer.ImageFor(Source, sprite) is not { } image)
			return null;
		var full = Rect(sprite).Intersect(image.Bounds);
		var columns = Enumerable.Range(full.Min.X, Math.Max(0, full.Dx)).Where(x => Enumerable.Range(full.Min.Y, Math.Max(0, full.Dy)).Any(y => image.At(x, y).A != 0)).ToArray();
		if (columns.Length == 0)
			return null;
		var gap = Enumerable.Range(1, columns.Length - 1).FirstOrDefault(index => columns[index] > columns[index - 1] + 2);
		var left = limb is Limb.LeftArm or Limb.LeftForearm or Limb.LeftLeg or Limb.LeftShin;
		var (from, to) = gap == 0 || limb is not (>= Limb.LeftArm and <= Limb.RightShin) ? (columns[0], columns[^1] + 1) : left == (facing != 0) ? (columns[gap], columns[^1] + 1) : (columns[0], columns[gap - 1] + 1);
		var rows = Enumerable.Range(full.Min.Y, full.Dy).Where(y => Enumerable.Range(from, to - from).Any(x => image.At(x, y).A != 0)).ToArray();
		return RectI.From(from, rows[0], to, rows[^1] + 1);
	}

	/// <summary>The drawn part of a limb's sprite where it stands when nothing moves.</summary>
	private RectI Drawn(int facing, Limb limb, PointI at) => Area(facing, limb) is { } drawn && this[facing, limb] is var link && Source.Sprites[link.Sprite] is var sprite ? drawn.Add(new PointI(at.X + link.X - sprite.Left, at.Y + link.Y - sprite.Top)) : RectI.From(at.X + 4, at.Y + 6, at.X + 28, at.Y + 28);

	/// <summary>Where a limb is joined to the body.</summary>
	private (double X, double Y) Joint(int facing, Limb limb)
	{
		var at = _bodyAt[facing];
		var box = Area(facing, Limb.Body) is { } drawn && Source.Sprites[this[facing, Limb.Body].Sprite] is var sprite ? drawn.Add(new PointI(at.X - sprite.Left, at.Y - sprite.Top)) : RectI.From(at.X + 4, at.Y + 6, at.X + 28, at.Y + 28);
		var leg = limb is Limb.LeftLeg or Limb.RightLeg;
		var y = leg ? box.Max.Y - 3.0 : box.Min.Y + 8.0;
		if (facing is 1 or 3)
			return ((box.Min.X + box.Max.X) / 2.0, y);
		var inset = leg ? box.Dx / 4.0 : 2.0;
		return ((limb is Limb.LeftArm or Limb.LeftLeg) == (facing == 2) ? box.Max.X - inset : box.Min.X + inset, y);
	}

	private LimbLink Usual(Limb limb, int facing)
	{
		var left = limb is Limb.LeftArm or Limb.LeftForearm or Limb.LeftLeg or Limb.LeftShin;
		var front = Turns(limb) && (facing == 2 || (facing == 1 && left) || (facing == 3 && !left));
		if (limb is Limb.LeftItem or Limb.RightItem)
			return new LimbLink(-1, 270, 0, 0, true);
		if (limb == Limb.Lying)
			return new LimbLink(-1, 90, 0, 0, false);
		if (limb == Limb.Sitting)
			return !_layered ? new LimbLink(-1, 90, 0, 0, false) : new LimbLink(Number("BODY", facing switch { 0 => RectI.From(0, 448, 32, 480), 1 => RectI.From(32, 640, 64, 672), 2 => RectI.From(96, 608, 128, 640), _ => RectI.From(96, 640, 128, 672) }, "body sitting " + Facings[facing]), 90, facing switch { 1 => -8, 3 => 8, _ => 0 }, facing switch { 0 => -4, 2 => 2, _ => 0 }, false, 0, false);
		if (!_layered)
		{
			var name = limb == Limb.Body && !Source.Sprites.Values.Any(sprite => sprite.Comment.Contains("body", StringComparison.OrdinalIgnoreCase)) ? "torso" : Names[(int)limb];
			var found = Source.Sprites.Values.Where(sprite => sprite.Rotation == 0 && sprite.Comment.Contains(name, StringComparison.OrdinalIgnoreCase)).OrderBy(sprite => sprite.Index).ToArray();
			return new LimbLink((found.FirstOrDefault(sprite => sprite.Comment.EndsWith(Facings[facing], StringComparison.OrdinalIgnoreCase)) ?? found.FirstOrDefault())?.Index ?? -1, 90, 0, 0, front);
		}
		RectI Cell(int top) => RectI.From(facing * 32, top, facing * 32 + 32, top + 32);
		var side = facing is 1 or 3;
		var (type, area) = limb switch
		{
			Limb.Hat => ("ATTR1", RectI.From(facing * 48, 0, facing * 48 + 48, 48)),
			Limb.Head => ("HEAD", RectI.From(0, facing * 32, 32, facing * 32 + 32)),
			Limb.Body => ("BODY", Cell(512)),
			Limb.LeftStep => ("BODY", Cell(side ? 544 : 576)),
			Limb.RightStep => ("BODY", Cell(side ? 576 : 544)),
			Limb.LeftArm or Limb.RightArm => ("BODY", Cell(480)),
			_ => ("", default),
		};
		return type == "" ? new LimbLink(-1, 90, 0, 0, front) : new LimbLink(Number(type, area, Names[(int)limb].ToLowerInvariant() + " " + Facings[facing]), Turns(limb) ? 270 : 90, 0, 0, front);
	}

	private int Number(string type, RectI area, string comment)
	{
		if (Source.Sprites.Values.FirstOrDefault(sprite => sprite.Type == type && sprite.Rotation == 0 && Rect(sprite) == area) is { } known)
			return known.Index;
		var number = Source.Sprites.Keys.DefaultIfEmpty(0).Max() + 1;
		Source.Sprites[number] = new Sprite { Index = number, Type = type, Left = area.Min.X, Top = area.Min.Y, Width = area.Dx, Height = area.Dy, Comment = comment };
		Source.Order.Add(number);
		return number;
	}

	/// <summary>The turn of a limb in every pose when it is one straight sprite and when it is bent at the elbow or knee.</summary>
	private static (int[] Straight, int[] Bent) Turned(Limb limb, IReadOnlyList<PosePoint[]> poses, double torso, int smooth)
	{
		var (from, middle, to) = limb switch { Limb.LeftArm or Limb.LeftForearm => (5, 7, 9), Limb.RightArm or Limb.RightForearm => (6, 8, 10), Limb.LeftLeg or Limb.LeftShin => (11, 13, 15), _ => (12, 14, 16) };
		int[] Between(int first, int second) => MotionRig.Steps(poses, pose => MotionRig.Length((pose[first].X, pose[first].Y), (pose[second].X, pose[second].Y)) < torso * 0.2 ? null : MotionRig.Angle(pose[first], pose[second]), 0, smooth, 90);
		if (limb is not (Limb.LeftForearm or Limb.RightForearm or Limb.LeftShin or Limb.RightShin))
			return (Between(from, to), Between(from, middle));
		var lower = Between(middle, to);
		return (lower, lower);
	}

	/// <summary>The degrees by which the torso leans to the right in every pose; a slight lean counts as upright, and more so from the front.</summary>
	private static int[] TiltLine(IReadOnlyList<PosePoint[]> poses, double torso, int[] facings, int smooth)
	{
		static PosePoint Middle(PosePoint first, PosePoint second) => new((first.X + second.X) / 2, (first.Y + second.Y) / 2, Math.Min(first.Score, second.Score));
		var steps = MotionRig.Steps(poses, pose => Middle(pose[5], pose[6]) is var neck && Middle(pose[11], pose[12]) is var hip && MotionRig.Length((neck.X, neck.Y), (hip.X, hip.Y)) < torso * 0.4 ? null : MotionRig.Angle(hip, neck), -90, smooth);
		var legs = MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => new[] { 11, 12, 15, 16 }.All(point => pose[point].Score >= MotionRig.Sure) ? (Math.Max(pose[15].Y, pose[16].Y) - (pose[11].Y + pose[12].Y) / 2) / torso : (double?)null)], 0), smooth);
		int Most(int index) => (int)(4 + (1 - Math.Clamp(legs[index] / 0.8, 0, 1)) * 8);
		return [.. steps.Select((step, index) => facings[index] is 0 or 2 && Math.Abs(step) < 3 ? 0 : Math.Clamp(step, -Most(index), Most(index)) * MotionRig.StepDegrees)];
	}

	private static int[] FacingLine(IReadOnlyList<PosePoint[]> poses, double torso)
	{
		var seen = poses.Select(pose =>
		{
			if (pose[5].Score < MotionRig.Sure || pose[6].Score < MotionRig.Sure)
				return -1;
			var width = (pose[5].X - pose[6].X) / torso;
			return width > 0.4 ? 2 : width < -0.4 ? 0 : pose[0].Score < MotionRig.Sure ? -1 : pose[0].X < (pose[5].X + pose[6].X) / 2 ? 1 : 3;
		}).ToArray();
		var line = new int[seen.Length];
		var current = seen.Where(facing => facing >= 0).GroupBy(facing => facing).MaxBy(group => group.Count())?.Key ?? 2;
		for (var index = 0; index < line.Length; index++)
		{
			var near = seen[Math.Max(0, index - 4)..Math.Min(seen.Length, index + 5)].Where(facing => facing >= 0).GroupBy(facing => facing).MaxBy(group => group.Count());
			line[index] = current = near is not null && near.Count() >= 6 ? near.Key : current;
		}
		return line;
	}

	/// <summary>Which body every pose needs: the usual one, the sitting or the lying one.</summary>
	private static Limb[] LowLine(IReadOnlyList<PosePoint[]> poses, double torso, int[] tilts, int smooth)
	{
		double[] Line(Func<PosePoint[], double> value, double unseen, params int[] points) => MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => points.All(point => pose[point].Score >= MotionRig.Sure) ? value(pose) / torso : (double?)null)], unseen), smooth);
		var legs = Line(pose => Math.Max(pose[15].Y, pose[16].Y) - (pose[11].Y + pose[12].Y) / 2, 1, 11, 12, 15, 16);
		var back = Line(pose => (pose[11].Y + pose[12].Y - pose[5].Y - pose[6].Y) / 2, 1, 5, 6, 11, 12);
		return [.. legs.Select((leg, index) => Math.Abs(leg) > 0.55 ? Limb.Body : back[index] > 0.6 && leg < 0.28 && Math.Abs(tilts[index]) < 45 ? Limb.Sitting : Math.Abs(back[index]) < 0.5 ? Limb.Lying : Limb.Body)];
	}

	/// <summary>Which foot steps in every pose: -1 the left, 1 the right, 0 none.</summary>
	private static int[] StepLine(IReadOnlyList<PosePoint[]> poses, double torso, int[] facings, int smooth)
	{
		double[] Apart(Func<PosePoint, double> value) => MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => pose[15].Score >= MotionRig.Sure && pose[16].Score >= MotionRig.Sure ? (value(pose[15]) - value(pose[16])) / torso : (double?)null)], 0), smooth);
		var (across, up) = (Apart(point => point.X), Apart(point => point.Y));
		return [.. facings.Select((facing, index) => facing is 1 or 3 ? Math.Abs(across[index]) < 0.45 ? 0 : across[index] < 0 == (facing == 1) ? -1 : 1 : Math.Abs(up[index]) < 0.18 ? 0 : up[index] < 0 ? -1 : 1)];
	}

	private static (int[] X, int[] Y, int[] Drop, int[] Lean) Moves(IReadOnlyList<PosePoint[]> poses, double torso, MotionOptions options)
	{
		var scale = TorsoPixels / torso;
		double[] Line(Func<PosePoint[], double> value, params int[] points) => MotionRig.Smooth(MotionRig.Fill([.. poses.Select(pose => points.All(point => pose[point].Score >= MotionRig.Sure) ? value(pose) : (double?)null)], 0), options.Smooth);
		var hip = Line(pose => (pose[11].X + pose[12].X) / 2, 11, 12);
		var neck = Line(pose => (pose[5].X + pose[6].X) / 2, 5, 6);
		var foot = Line(pose => new[] { 0, 9, 10, 15, 16 }.Where(point => pose[point].Score >= MotionRig.Sure).Max(point => pose[point].Y), 15, 16);
		var tall = Line(pose => Math.Max(pose[15].Y, pose[16].Y) - (pose[5].Y + pose[6].Y) / 2, 5, 6, 15, 16);
		static double Rank(double[] line, double part) => line.Order().ElementAt((int)((line.Length - 1) * part));
		var (middle, ground, stand) = (Rank(hip, 0.5), Rank(foot, 0.5), Math.Max(1, Rank(tall, 0.9)));
		static int[] Pixels(double[] line, Func<double, double> value) => [.. line.Select(at => (int)Math.Round(value(at)))];
		return (Pixels(hip, at => (at - middle) * scale * options.Movement), Pixels(foot, at => (at - ground) * scale * options.Movement), Pixels(tall, at => Math.Clamp((1 - at / stand) * 12, 0, 7)), [.. neck.Select((at, index) => (int)Math.Round(Math.Clamp((at - hip[index]) * scale * 0.5, -4, 4)))]);
	}
}
