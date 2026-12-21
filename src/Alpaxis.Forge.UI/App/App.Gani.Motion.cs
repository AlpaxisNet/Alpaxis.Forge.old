using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>Everything set up in the motion importer, as it is stored.</summary>
public sealed class MotionSetupData
{
	/// <summary>The path of the video.</summary>
	public string Video { get; set; } = "";

	/// <summary>The length of the video in seconds.</summary>
	public double Length { get; set; }

	/// <summary>Where the part that is read starts, in seconds.</summary>
	public string Start { get; set; } = "0";

	/// <summary>How long the part that is read is, in seconds.</summary>
	public string Span { get; set; } = "5";

	/// <summary>The points found: across, down and score of each point of each pose, as 32-bit numbers.</summary>
	public byte[] Poses { get; set; } = [];

	/// <summary>The name of the character.</summary>
	public string Name { get; set; } = "";

	/// <summary>The gani of the character; null when it is an image.</summary>
	public byte[]? Gani { get; set; }

	/// <summary>The picture of the character as PNG.</summary>
	public byte[]? Image { get; set; }

	/// <summary>The joints of the picture, across and down in turn.</summary>
	public double[] Joints { get; set; } = [];

	/// <summary>Whether sprites are linked instead of cut.</summary>
	public bool Linked { get; set; }

	/// <summary>The links of the limbs.</summary>
	public List<LimbChange> Links { get; set; } = [];

	/// <summary>The points put in their right place.</summary>
	public List<PoseFix> Fixes { get; set; } = [];

	/// <summary>The sounds that play.</summary>
	public List<MotionSound> Sounds { get; set; } = [];

	/// <summary>Where the person to follow was picked in the video.</summary>
	public List<MotionPick> Picks { get; set; } = [];

	/// <summary>What the animation does.</summary>
	public MotionOptions Options { get; set; } = new();
}

/// <summary>The JSON shape of a motion setup, described at build time.</summary>
[JsonSerializable(typeof(MotionSetupData))]
internal sealed partial class MotionJson : JsonSerializerContext
{
}

public sealed partial class ForgeEditor
{
	private const string MotionSheet = "_parts.png";
	private const string MotionPreview = "forge-motion-preview.png";
	private const string MotionSetupExtension = ".motion";
	private const string MotionRigExtension = ".rig";
	private const int MotionPictureLimit = 300;
	private const int MotionUndoLimit = 100;
	private const int MotionPoints = 17;

	private sealed record MotionState(PixelImage? Image, (double X, double Y)[] Joints, string Name, string Source, SpriteRig? Rig, IReadOnlyList<LimbChange> Links, bool Linked, List<PoseFix> Fixes, List<MotionSound> Sounds, MotionOptions Options);

	private PixelImage? _motionImage;
	private (double X, double Y)[] _motionJoints = [];
	private string _motionName = "";
	private string _motionSource = "";
	private string _motionVideo = "";
	private double _motionLength;
	private double _motionReadFrom;
	private IReadOnlyList<PosePoint[]> _motionFound = [];
	private IReadOnlyList<PosePoint[]> _motionPoses = [];
	private List<PoseFix> _motionFixes = [];
	private List<MotionSound> _motionSounds = [];
	private List<MotionPick> _motionPicks = [];
	private List<MotionPicture> _motionPictures = [];
	private int _motionStride = 1;
	private bool _motionReread;
	private MotionRig? _motionRig;
	private Animation? _motionAnimation;
	private MotionOptions _motionOptions = new();
	private string _motionStatus = "";
	private bool _motionBusy;
	private readonly List<MotionState> _motionUndo = [];
	private readonly List<MotionState> _motionRedo = [];
	private byte[]? _motionStored;
	private PosePoint[]? _motionPoseCopy;

	private void OpenMotion()
	{
		_motionStatus = "";
		var (animation, view, doc) = ActiveGani();
		if (!_motionBusy && animation is { Movie: false } && view is not null && doc is not null && !animation.Sprites.Values.Any(sprite => sprite.CustomImage.EndsWith(MotionSheet, StringComparison.OrdinalIgnoreCase)) && doc.Title.TrimStart('*') is var source && _motionSource != source && MotionCharacter(animation, view.Frame, GaniEffectiveDir(animation, view.Dir)) is { } shown)
		{
			KeepMotion();
			UseMotionGani(animation, shown);
			(_motionName, _motionSource) = (GoPath.Base(source), source);
		}
		else if (_motionImage is null)
		{
			if (Assets.Read("ganis/idle.gani") is { } data && Animation.Parse(data) is var idle && MotionCharacter(idle, 0, 2) is { } standing)
				UseMotionGani(idle, standing);
			else
				UseMotionImage(Assets.Image("images/no.png"));
		}
		OpenUtility(DocKind.Motion, "Import Motion");
	}

	/// <summary>The character a gani shows in one frame, without its shadow, shield and sword; null when it shows none.</summary>
	private PixelImage? MotionCharacter(Animation animation, int frame, int direction)
	{
		var (picture, _) = GaniRenderer.RenderFrame(animation, frame, animation.SingleDir ? 0 : direction, 1, new Dictionary<string, bool> { ["SPRITES"] = true, ["SHIELD"] = true, ["SWORD"] = true });
		if (picture.Width < 12 || picture.Height < 16)
			return null;
		var plain = new PixelImage(picture.Width, picture.Height);
		for (var y = 0; y < picture.Height; y++)
			for (var x = 0; x < picture.Width; x++)
				plain.Set(x, y, PixelImage.Unpremultiply(picture.At(x, y)));
		return plain;
	}

	private void UseMotionGani(Animation animation, PixelImage shown)
	{
		UseMotionImage(shown);
		_motionSprites = new SpriteRig(animation, GaniRenderer);
		_motionLinked = _motionSprites.Ready;
		BuildMotion();
	}

	private void UseMotionImage(PixelImage? image)
	{
		(_motionSprites, _motionLinked, _motionSource, _motionCutting, _motionScroll) = (null, false, "", false, 0);
		_motionImage = image;
		_motionRig = null;
		_motionJoints = image is null ? [] : MotionRig.Place(image, []);
		BuildMotion();
	}

	private MotionState MotionNow() => new(_motionImage, [.. _motionJoints], _motionName, _motionSource, _motionSprites, _motionSprites?.Links ?? [], _motionLinked, [.. _motionFixes], [.. _motionSounds], _motionOptions);

	/// <summary>Remembers the setup before a change, so the change can be undone.</summary>
	private void KeepMotion()
	{
		_motionUndo.Add(MotionNow());
		if (_motionUndo.Count > MotionUndoLimit)
			_motionUndo.RemoveAt(0);
		_motionRedo.Clear();
	}

	/// <summary>Forgets the last remembered setup when nothing changed since.</summary>
	private void SettleMotion()
	{
		if (_motionUndo.Count == 0 || _motionUndo[^1] is not { } last || MotionNow() is not { } now)
			return;
		if (ReferenceEquals(last.Rig, now.Rig) && ReferenceEquals(last.Image, now.Image) && last.Options == now.Options && last.Linked == now.Linked && last.Joints.SequenceEqual(now.Joints) && last.Links.SequenceEqual(now.Links) && last.Fixes.SequenceEqual(now.Fixes) && last.Sounds.SequenceEqual(now.Sounds))
			_motionUndo.RemoveAt(_motionUndo.Count - 1);
	}

	private void StepMotionHistory(List<MotionState> from, List<MotionState> to)
	{
		if (_motionBusy || from.Count == 0)
			return;
		to.Add(MotionNow());
		var state = from[^1];
		from.RemoveAt(from.Count - 1);
		(_motionImage, _motionName, _motionSource, _motionSprites, _motionLinked, _motionOptions) = (state.Image, state.Name, state.Source, state.Rig, state.Linked, state.Options);
		(_motionJoints, _motionFixes, _motionSounds, _motionRig) = ([.. state.Joints], [.. state.Fixes], [.. state.Sounds], null);
		if (state.Rig is { } rig)
			rig.Links = state.Links;
		BuildMotion();
	}

	/// <summary>Makes the animation again after a change.</summary>
	private void BuildMotion()
	{
		(_motionAnimation, _motionStored) = (null, null);
		_motionPoses = MotionPosed ? PoseFixes.Keyed(_motionFound, _motionFixes) : PoseFixes.Apply(_motionFound, _motionFixes);
		if (_motionImage is not { } image)
			return;
		try
		{
			if (_motionLinked && _motionSprites is { } sprites)
			{
				_motionAnimation = _motionPoses.Count == 0 ? null : sprites.Animate(_motionPoses, _motionOptions);
				return;
			}
			if (_motionRig is null)
			{
				_motionRig = new MotionRig(image, _motionJoints);
				Assets.SetCustomImage(MotionPreview, ImageCodec.EncodePng(_motionRig.Sheet));
			}
			_motionAnimation = _motionPoses.Count == 0 ? null : _motionRig.Animate(_motionPoses, MotionPreview, _motionOptions);
		}
		catch (InvalidOperationException failure)
		{
			_motionStatus = failure.Message;
		}
	}

	/// <summary>Whether the motion is posed by hand instead of read from a video.</summary>
	private bool MotionPosed => _motionVideo == "" && _motionFound.Count > 0;

	/// <summary>Starts a motion without a video: a standing person whose points are posed step by step.</summary>
	private void PoseMotion(bool fresh)
	{
		if (_motionBusy)
			return;
		var length = MotionSeconds("motionSpan");
		if (length <= 0)
		{
			_motionStatus = "Enter the length in seconds.";
			return;
		}
		_motionFound = PoseFixes.Standing(Math.Clamp((int)Math.Round(length * 1000 / MotionRig.FrameMilliseconds), 2, 1200));
		(_motionStatus, _motionPlaying, _motionPose) = ("Go to a step and drag the points; the steps between are filled in", false, fresh ? 0 : Math.Min(_motionPose, _motionFound.Count - 1));
		_motionOptions = _motionOptions with { First = 0, Count = int.MaxValue };
		if (fresh)
		{
			(_motionVideo, _motionLength, _motionReadFrom, _motionFixes, _motionSounds, _motionPicks, _motionPictures) = ("", 0, 0, [], [], [], []);
			_motionOptions = _motionOptions with { Turn = false };
			_motionThumbs.Clear();
			_motionSprites?.ClearChanges();
			_motionUndo.Clear();
			_motionRedo.Clear();
			Input("motionStart").SetText("0");
		}
		BuildMotion();
	}

	private async Task MotionWorkAsync(Func<Task> work)
	{
		_motionBusy = true;
		try
		{
			await work().ConfigureAwait(true);
		}
		catch (Exception failure) when (failure is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
		{
			_motionStatus = failure.Message;
		}
		finally
		{
			_motionBusy = false;
			Host.RequestFrame();
		}
	}

	private Progress<T> MotionProgress<T>(Func<T, string> text) => new(value =>
	{
		if (!_motionBusy)
			return;
		_motionStatus = text(value);
		Host.RequestFrame();
	});

	private async Task MotionFileAsync(IMotionHost host)
	{
		if (await host.PickMotionFileAsync().ConfigureAwait(true) is { Length: > 0 } path)
			await MotionPathAsync(host, path).ConfigureAwait(true);
	}

	/// <summary>Uses a file: a setup, a character as gani or image, or else a video.</summary>
	private async Task MotionPathAsync(IMotionHost host, string path)
	{
		var extension = GoPath.Ext(path).ToLowerInvariant();
		if (extension is not (MotionSetupExtension or MotionRigExtension or ".gani" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif"))
		{
			await MotionVideoAsync(host, path).ConfigureAwait(true);
			return;
		}
		await MotionWorkAsync(async () =>
		{
			var data = await Storage.ReadAsync(path).ConfigureAwait(true) ?? throw new InvalidOperationException("This file cannot be read.");
			_motionStatus = "";
			if (extension == MotionSetupExtension)
			{
				KeepMotion();
				if (!UseMotionSetup(data))
					throw new InvalidOperationException("This file is not a motion setup.");
				return;
			}
			if (extension == MotionRigExtension)
			{
				KeepMotion();
				if (!UseMotionRig(data))
					throw new InvalidOperationException("This file is not a rig.");
				return;
			}
			if (extension == ".gani")
			{
				var gani = Animation.Parse(data);
				var shown = MotionCharacter(gani, 0, 2) ?? throw new InvalidOperationException("This gani shows no character.");
				KeepMotion();
				UseMotionGani(gani, shown);
				_motionName = GoPath.Base(path);
				return;
			}
			var image = MotionRig.Cutout(ImageCodec.Decode(data) ?? throw new InvalidOperationException("This file is not an image that can be read."));
			KeepMotion();
			UseMotionImage(image);
			_motionName = GoPath.Base(path);
			await host.PrepareMotionAsync(MotionProgress<string>(text => text)).ConfigureAwait(true);
			_motionJoints = MotionRig.Place(image, await host.FindPoseAsync(image).ConfigureAwait(true));
			(_motionRig, _motionStatus) = (null, "");
			BuildMotion();
		}).ConfigureAwait(true);
	}

	private async Task MotionVideoAsync(IMotionHost host, string path)
	{
		await MotionWorkAsync(async () =>
		{
			await host.PrepareMotionAsync(MotionProgress<string>(text => text)).ConfigureAwait(true);
			_motionLength = await host.VideoLengthAsync(path).ConfigureAwait(true);
			(_motionVideo, _motionReread) = (path, false);
			(_motionFound, _motionFixes, _motionPictures, _motionPose, _motionSounds, _motionPicks) = ([], [], [], 0, [], []);
			_motionThumbs.Clear();
			_motionSprites?.ClearChanges();
			_motionUndo.Clear();
			_motionRedo.Clear();
			_motionOptions = _motionOptions with { First = 0, Count = int.MaxValue };
			Input("motionStart").SetText("0");
			Input("motionSpan").SetText(Math.Min(5, _motionLength).ToString("0.##", CultureInfo.InvariantCulture));
			_motionReadFrom = 0;
			BuildMotion();
		}).ConfigureAwait(true);
		if (_motionVideo == path)
			await MotionReadAsync(host).ConfigureAwait(true);
	}

	private void CopyMotionPose()
	{
		if (_motionPose < _motionPoses.Count)
			_motionPoseCopy = [.. _motionPoses[_motionPose]];
	}

	/// <summary>Puts every known point of a pose in its place at this step.</summary>
	private void PasteMotionPose(PosePoint[]? pose)
	{
		if (pose is null || _motionBusy || _motionPoses.Count == 0)
			return;
		KeepMotion();
		_motionPlaying = false;
		_motionFixes.RemoveAll(fix => fix.At == _motionPose);
		_motionFixes.AddRange(pose.Select((point, number) => (point, number)).Where(entry => entry.point.Score >= MotionRig.Sure).Select(entry => new PoseFix(_motionPose, entry.number, entry.point.X, entry.point.Y)));
		BuildMotion();
	}

	private double MotionSeconds(string id) => double.TryParse(Input(id).Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : -1;

	/// <summary>Reads the chosen part of the video; fixes and changes stay at their place in the video.</summary>
	private Task MotionReadAsync(IMotionHost host) => MotionWorkAsync(async () =>
	{
		var (start, length) = (MotionSeconds("motionStart"), MotionSeconds("motionSpan"));
		if (start < 0 || length <= 0)
			throw new InvalidOperationException("Enter the start and the length in seconds.");
		await host.PrepareMotionAsync(MotionProgress<string>(text => text)).ConfigureAwait(true);
		var rate = 1000 / MotionRig.FrameMilliseconds;
		var pictures = _motionPictures = [];
		_motionThumbs.Clear();
		_motionStride = Math.Max(1, (int)Math.Ceiling(Math.Min(length, Math.Max(0, _motionLength - start)) * rate / MotionPictureLimit));
		var (count, stride) = (0, _motionStride);
		var found = await host.ReadMotionAsync(_motionVideo, start, length, rate, _motionPicks, new Progress<MotionPicture>(picture =>
		{
			if (count++ % stride == 0)
				pictures.Add(picture);
			if (_motionBusy)
				_motionStatus = "Reading the motion... " + (int)(picture.Done * 100) + "%";
			Host.RequestFrame();
		})).ConfigureAwait(true);
		var by = (int)Math.Round((_motionReadFrom - start) * rate);
		if (by != 0 || found.Count != _motionFound.Count)
			_motionOptions = _motionOptions with { First = 0, Count = int.MaxValue };
		if (by != 0)
		{
			_motionFixes = [.. _motionFixes.Select(fix => fix with { At = fix.At + by })];
			_motionSounds = [.. _motionSounds.Select(sound => sound with { At = sound.At + by })];
			_motionSprites?.ShiftChanges(by);
			_motionUndo.Clear();
			_motionRedo.Clear();
		}
		(_motionFound, _motionReadFrom, _motionStatus, _motionReread) = (found, start, "", false);
		_motionPose = Math.Clamp(_motionPose, 0, found.Count - 1);
		BuildMotion();
	});

	/// <summary>The setup as it is stored; the same bytes until it changes.</summary>
	private byte[] MotionSetup()
	{
		if (_motionStored is not null)
			return _motionStored;
		var numbers = _motionFound.SelectMany(pose => pose.SelectMany(point => new[] { (float)point.X, (float)point.Y, (float)point.Score })).ToArray();
		return _motionStored = JsonSerializer.SerializeToUtf8Bytes(new MotionSetupData
		{
			Video = _motionVideo,
			Length = _motionLength,
			Start = _motionReadFrom.ToString("0.###", CultureInfo.InvariantCulture),
			Span = (_motionFound.Count * MotionRig.FrameMilliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture),
			Poses = MemoryMarshal.AsBytes(numbers.AsSpan()).ToArray(),
			Name = _motionName,
			Gani = _motionSprites?.Source.Encode(),
			Image = _motionImage is { } image ? ImageCodec.EncodePng(image) : null,
			Joints = [.. _motionJoints.SelectMany(joint => new[] { joint.X, joint.Y })],
			Linked = _motionLinked,
			Links = [.. _motionSprites?.Links ?? []],
			Fixes = _motionFixes,
			Sounds = _motionSounds,
			Picks = _motionPicks,
			Options = _motionOptions,
		}, MotionJson.Default.MotionSetupData);
	}

	/// <summary>Takes a stored setup; false when the data is none.</summary>
	private bool UseMotionSetup(byte[] data)
	{
		MotionSetupData? setup;
		try
		{
			setup = JsonSerializer.Deserialize(data, MotionJson.Default.MotionSetupData);
		}
		catch (JsonException)
		{
			return false;
		}
		if (setup is null)
			return false;
		var numbers = MemoryMarshal.Cast<byte, float>(setup.Poses).ToArray();
		(_motionVideo, _motionLength, _motionPictures, _motionPose) = (setup.Video, setup.Length, [], 0);
		_motionThumbs.Clear();
		_motionFound = [.. numbers.Chunk(MotionPoints * 3).Where(pose => pose.Length == MotionPoints * 3).Select(pose => pose.Chunk(3).Select(point => new PosePoint(point[0], point[1], point[2])).ToArray())];
		Input("motionStart").SetText(setup.Start);
		Input("motionSpan").SetText(setup.Span);
		_motionReadFrom = Math.Max(0, MotionSeconds("motionStart"));
		UseMotionCharacter(setup);
		(_motionFixes, _motionOptions) = (setup.Fixes, setup.Options);
		(_motionSounds, _motionPicks, _motionReread) = (setup.Sounds, setup.Picks, _motionVideo != "");
		BuildMotion();
		return true;
	}

	private static string MotionStem(string file) => GoPath.Base(file)[..^GoPath.Ext(file).Length].Replace(' ', '_').Replace(',', '_');

	private string MotionFileName() => MotionStem(_motionVideo != "" ? _motionVideo : _motionName == "" ? "new" : _motionName) + "_motion";

	private void UseMotionCharacter(MotionSetupData setup)
	{
		if (setup.Image is { } picture && ImageCodec.Decode(picture) is { } image)
		{
			UseMotionImage(image);
			if (setup.Joints.Length == _motionJoints.Length * 2)
				_motionJoints = [.. setup.Joints.Chunk(2).Select(joint => (joint[0], joint[1]))];
		}
		if (setup.Gani is { } gani)
			_motionSprites = new SpriteRig(Animation.Parse(gani), GaniRenderer) { Links = setup.Links };
		(_motionName, _motionLinked, _motionRig) = (setup.Name, setup.Linked && _motionSprites is not null, null);
	}

	/// <summary>Takes only the character with its links from a stored rig; the motion stays.</summary>
	private bool UseMotionRig(byte[] data)
	{
		try
		{
			if (JsonSerializer.Deserialize(data, MotionJson.Default.MotionSetupData) is not { Image: not null } setup)
				return false;
			UseMotionCharacter(setup);
		}
		catch (JsonException)
		{
			return false;
		}
		BuildMotion();
		return true;
	}

	private Task SaveMotionRigAsync() => MotionWorkAsync(async () =>
	{
		var data = JsonSerializer.SerializeToUtf8Bytes(new MotionSetupData
		{
			Name = _motionName,
			Gani = _motionSprites?.Source.Encode(),
			Image = _motionImage is { } image ? ImageCodec.EncodePng(image) : null,
			Joints = [.. _motionJoints.SelectMany(joint => new[] { joint.X, joint.Y })],
			Linked = _motionLinked,
			Links = [.. (_motionSprites?.Links ?? []).Where(change => change.From == 0)],
		}, MotionJson.Default.MotionSetupData);
		if (await Host.SaveFileAsync((_motionName == "" ? "character" : MotionStem(_motionName)) + MotionRigExtension, data).ConfigureAwait(true) is { } saved)
			_motionStatus = "Saved " + saved.Name;
	});

	private Task SaveMotionSetupAsync() => MotionWorkAsync(async () =>
	{
		if (await Host.SaveFileAsync(MotionFileName() + MotionSetupExtension, MotionSetup()).ConfigureAwait(true) is { } saved)
			_motionStatus = "Saved " + saved.Name;
	});

	private Task MotionCreateAsync() => MotionWorkAsync(async () =>
	{
		var linked = _motionLinked ? _motionSprites : null;
		if (_motionPoses.Count == 0 || (linked is null && _motionRig is null))
			throw new InvalidOperationException("Choose a video of a person or start a new motion first.");
		var name = MotionFileName();
		var (poses, options) = (_motionPoses, _motionOptions);
		byte[] Made(string sheet)
		{
			var animation = linked?.Animate(poses, options) ?? _motionRig!.Animate(poses, sheet, options);
			MotionSound.Put(animation, _motionSounds, options);
			return animation.Encode();
		}
		if (await Host.SaveFileAsync(name + ".gani", Made(name + MotionSheet)).ConfigureAwait(true) is not { } saved)
			return;
		var sheet = MotionStem(saved.Name) + MotionSheet;
		var data = Made(sheet);
		var picture = linked is null ? ImageCodec.EncodePng(_motionRig!.Sheet) : null;
		if (saved.Path != "")
		{
			if (picture is not null)
				await Storage.WriteAsync(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(saved.Path) ?? "", sheet), picture).ConfigureAwait(true);
			await Storage.WriteAsync(saved.Path, data).ConfigureAwait(true);
		}
		if (picture is not null)
			Assets.SetCustomImage(sheet, picture);
		if (Docs.FindIndex(doc => doc.GaniPath == saved.Path && saved.Path != "") is >= 0 and var open)
			Docs.RemoveAt(open);
		OpenGani(saved.Name, data, saved.Path);
		_motionSource = saved.Name;
		_motionStatus = Status = "Created " + saved.Name + (picture is null ? "" : " and " + sheet);
	});

	/// <summary>Runs the shortcuts of the motion importer; returns whether the key was used.</summary>
	private bool HandleMotionKey(KeyEventData key)
	{
		if (AnyModal())
			return false;
		var many = (key.Modifiers & KeyModifiers.Shift) != 0;
		if ((key.Modifiers & KeyModifiers.Ctrl) != 0)
		{
			switch (key.Name)
			{
				case "Z":
					StepMotionHistory(many ? _motionRedo : _motionUndo, many ? _motionUndo : _motionRedo);
					return true;
				case "Y":
					StepMotionHistory(_motionRedo, _motionUndo);
					return true;
				case "C":
					CopyMotionPose();
					return true;
				case "V":
					PasteMotionPose(_motionPoseCopy);
					return true;
				case "S":
					Fire(SaveMotionSetupAsync);
					return true;
			}
			return false;
		}
		switch (key.Name)
		{
			case KeyNames.Space:
				PlayMotion(!_motionPlaying);
				return true;
			case KeyNames.LeftArrow:
				GoToMotion(_motionPose - (many ? 10 : 1));
				return true;
			case KeyNames.RightArrow:
				GoToMotion(_motionPose + (many ? 10 : 1));
				return true;
			case KeyNames.Home:
				GoToMotion(MotionFirst);
				return true;
			case KeyNames.End:
				GoToMotion(MotionLast);
				return true;
			case "K" when MotionPosed:
				KeyMotionPose();
				return true;
			case "I":
				TrimMotion(_motionPose, MotionLast);
				return true;
			case "O":
				TrimMotion(MotionFirst, _motionPose);
				return true;
		}
		return false;
	}
}
