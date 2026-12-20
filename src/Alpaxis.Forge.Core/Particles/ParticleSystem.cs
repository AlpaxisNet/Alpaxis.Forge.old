using System;
using System.Collections.Generic;
using System.Linq;

namespace Alpaxis.Forge.Particles;

/// <summary>A running emitter positioned in tiles.</summary>
public sealed class ParticleSystem
{
	/// <summary>The length of one simulation step: a thirtieth of a second.</summary>
	public const double FrameDelta = 1.0 / 30;

	private readonly Dictionary<int, double> _nextGlobal = [];
	private readonly Dictionary<int, double> _nextTemplate = [];
	private readonly HashSet<int> _globalDone = [];
	private readonly HashSet<int> _templateDone = [];
	private readonly List<ParticleSystem> _children = [];
	private List<string> _heard = [];
	private ParticleSystem? _drop;
	private double _clock;
	private double _lastEmit;
	private double _delay;
	private double _templateClock;
	private double _pending;
	private bool _started;
	private bool _burst;

	/// <summary>Makes a system whose emitter starts at a tile position; a position in the configuration wins.</summary>
	public ParticleSystem(ParticleConfig config, double x = 0, double y = 0)
	{
		if (config.X is { } fixedX)
			x = fixedX;
		if (config.Y is { } fixedY)
			y = fixedY;
		Config = Prepared(config);
		Emit = config.EmitAutomatically;
		X = x;
		Y = y;
		Frozen = config.Frozen;
		_pending = config.AdvanceTime;
		foreach (var child in config.Emitters)
			_children.Add(new ParticleSystem(child));
		_delay = ParticleRandom.Between(config.DelayMin, config.DelayMax);
	}

	/// <summary>The configuration, with the system's own copies of the particle types.</summary>
	public ParticleConfig Config { get; private set; }

	private static ParticleConfig Prepared(ParticleConfig source)
	{
		var config = source.Clone();
		if (config.MaxParticles <= 0)
			config.MaxParticles = 100000;
		config.MaxParticles = Math.Min(config.MaxParticles, 100000);
		config.NrofParticles = Math.Max(0, Math.Min(config.NrofParticles, 1000));
		if (config.ParticleTypes <= 0)
			config.ParticleTypes = Math.Max(1, source.Particles.Count);
		if (config.ParticleLifetime == 0)
			config.ParticleLifetime = 1;
		return config;
	}

	/// <summary>Takes the settings and positions of a changed configuration of the same emitters while the live particles keep flying.</summary>
	public void Retarget(ParticleConfig next)
	{
		Config = Prepared(next);
		if (next.X is { } fixedX)
			X = fixedX;
		if (next.Y is { } fixedY)
			Y = fixedY;
		for (var index = 0; index < _children.Count && index < next.Emitters.Count; index++)
			_children[index].Retarget(next.Emitters[index]);
	}

	/// <summary>The live particles.</summary>
	public List<Particle> Particles { get; private set; } = [];

	/// <summary>The emitter's horizontal position in tiles.</summary>
	public double X { get; set; }

	/// <summary>The emitter's vertical position in tiles.</summary>
	public double Y { get; set; }

	/// <summary>The screen width in pixels, for clipping to the screen.</summary>
	public double ScreenW { get; set; } = 800;

	/// <summary>The screen height in pixels, for clipping to the screen.</summary>
	public double ScreenH { get; set; } = 600;

	/// <summary>Whether the simulation is stopped.</summary>
	public bool Frozen { get; set; }

	/// <summary>Whether the emitter emits by itself.</summary>
	public bool Emit { get; set; }

	/// <summary>The number of live particles.</summary>
	public int Count => Layers().Sum(layer => layer.Particles.Count);

	/// <summary>Takes the sounds of the particles made since the last call.</summary>
	public List<string> Sounds()
	{
		var heard = _heard;
		_heard = [];
		foreach (var child in Nested())
			heard.AddRange(child.Sounds());
		return heard;
	}

	/// <summary>Lists every emitter in the order they are drawn.</summary>
	public List<ParticleSystem> Layers()
	{
		var layers = new List<ParticleSystem>();
		void Walk(ParticleSystem emitter)
		{
			if (emitter._children.Count == 0)
				layers.Add(emitter);
			foreach (var child in emitter.Nested())
				Walk(child);
		}
		Walk(this);
		return [.. layers.OrderBy(layer => layer.Config.Layer)];
	}

	/// <summary>Visits shown pictures and live particles in draw order; the flag tells whether the emitter has one image type.</summary>
	public void Each(Action<Particle, bool> visit)
	{
		var next = 0;
		void Statics(int layer)
		{
			for (; next < Config.Statics.Count && Config.Statics[next].Layer <= layer; next++)
			{
				var item = Config.Statics[next];
				var picture = new Particle(new ParticleTemplate { Image = item.Image, Mode = item.Mode, StretchX = 1, StretchY = 1 }) { X = item.X, Y = item.Y, CurZoom = item.Zoom, CurAlpha = item.Alpha, CurRed = item.Red, CurGreen = item.Green, CurBlue = item.Blue };
				visit(picture, false);
			}
		}
		foreach (var emitter in Layers())
		{
			Statics(emitter.Config.Layer);
			var images = emitter.Config.Particles.Count(template => template.Image != "");
			for (var n = 0; n < emitter.Particles.Count; n++)
			{
				var index = emitter.Config.FirstInFront ? n : emitter.Particles.Count - 1 - n;
				var particle = emitter.Particles[index];
				if (emitter.Config.AttachPosition)
				{
					particle = particle.CloneParticle();
					particle.X += emitter.X;
					particle.Y += emitter.Y;
				}
				visit(particle, images == 1);
			}
		}
		Statics(int.MaxValue);
	}

	/// <summary>Removes every live particle.</summary>
	public void Clear()
	{
		Particles = [];
		_drop = null;
		_heard = [];
		foreach (var child in _children)
			child.Clear();
	}

	/// <summary>Advances the simulation by one displayed frame of dt seconds; a frame longer than a quarter second is skipped.</summary>
	public void Update(double dt)
	{
		if (dt > 0.25)
			return;
		Step(Math.Max(0, Math.Min(dt, FrameDelta)));
	}

	/// <summary>Advances the simulation by exactly dt seconds.</summary>
	public void Step(double dt)
	{
		if (_pending > 0)
		{
			var pending = _pending;
			_pending = 0;
			for (var ran = 0.0; ran < pending; ran += FrameDelta)
				Step(Math.Min(FrameDelta, pending - ran));
		}
		if (Frozen)
			return;
		_clock += dt;
		if (_children.Count > 0)
		{
			foreach (var child in _children)
			{
				child.Emit = Emit && child.Config.EmitAutomatically;
				child.Step(dt);
			}
			return;
		}
		if (Config.Orbit is { } orbit)
		{
			var environment = ParticleExpression.CreateEnvironment(orbit.Var, orbit.Value, _clock);
			if (orbit.X != "")
			{
				X = ParticleExpression.Value(orbit.X, environment);
				environment["x"] = X;
			}
			if (orbit.Y != "")
			{
				Y = ParticleExpression.Value(orbit.Y, environment);
				environment["y"] = Y;
			}
			if (orbit.Angle != "" && Config.Particles.Count > 0)
				Config.Particles[0].Angle = ParticleExpression.Value(orbit.Angle, environment);
		}
		StepTemplates(dt);
		if (_drop is not null)
		{
			_drop.X = X;
			_drop.Y = Y;
			_drop.Step(dt);
		}
		if (!_burst)
		{
			_burst = true;
			foreach (var burst in Config.Emits)
				EmitBurst(burst.At);
		}
		if (Emit && Config.Particles.Count > 0)
		{
			if (!_started)
			{
				_started = true;
				_lastEmit = _clock;
			}
			else if (_clock - _lastEmit >= Math.Max(_delay, FrameDelta) - 1e-9)
			{
				EmitBurst(null);
				_lastEmit = _clock;
				_delay = ParticleRandom.Between(Config.DelayMin, Config.DelayMax);
			}
		}
		var triggered = new Dictionary<int, bool>();
		for (var index = 0; index < Config.Modifiers.Count; index++)
		{
			var modifier = Config.Modifiers[index];
			triggered[index] = modifier.IsGlobal && modifier.Type == "impulse" && _clock >= _nextGlobal.GetValueOrDefault(index);
		}
		var onceApplied = new HashSet<int>();
		var alive = new List<Particle>();
		var scale = Scale();
		foreach (var particle in Particles)
		{
			var age = particle.Age + dt;
			if (age >= particle.Life)
			{
				DropAt(particle);
				continue;
			}
			for (var index = 0; index < Config.Modifiers.Count; index++)
			{
				var modifier = Config.Modifiers[index];
				if (modifier.IsGlobal)
					continue;
				if (modifier.Type == "range")
					particle.Ramp(modifier, age, dt, scale);
				else if (modifier.Type is "once" or "impulse")
					particle.Fire(index, modifier, age, scale);
			}
			for (var index = 0; index < Config.Modifiers.Count; index++)
			{
				var modifier = Config.Modifiers[index];
				if (!modifier.IsGlobal)
					continue;
				var inside = particle.Age >= modifier.MinTime && particle.Age <= modifier.MaxTime;
				if (modifier.Type == "impulse" && triggered[index])
				{
					particle.Change(modifier, scale);
				}
				else if (modifier.Type == "range")
				{
					particle.Ramp(modifier, particle.Age, dt, scale);
				}
				else if (modifier.Type == "once" && inside && !_globalDone.Contains(index))
				{
					particle.Change(modifier, scale);
					onceApplied.Add(index);
				}
			}
			particle.Step(dt, scale);
			if (Config.AutoRotation)
				particle.AutoRotate();
			if (Config.CheckBelowTerrain && particle.Z <= 0)
			{
				particle.Z = 0;
				DropAt(particle);
				continue;
			}
			if (Config.ForceAboveTerrain && particle.Z < 0)
				particle.Z = 0;
			if (Clip(particle))
				alive.Add(particle);
		}
		Particles = alive;
		for (var index = 0; index < Config.Modifiers.Count; index++)
		{
			var modifier = Config.Modifiers[index];
			if (triggered[index])
				_nextGlobal[index] = _clock + Math.Max(0, ParticleRandom.Between(modifier.MinTime, modifier.MaxTime));
			if (onceApplied.Contains(index))
				_globalDone.Add(index);
		}
	}

	private List<ParticleSystem> Nested() => _drop is null ? _children : [.. _children, _drop];

	/// <summary>The factor on particle movement, the emission offset and added positions.</summary>
	private double Scale() => Config.MoveScale is { } factor ? Config.ParticleLifetime * factor : Config.ParticleLifetime;

	private void StepTemplates(double dt)
	{
		if (Config.TemplateModifiers.Count == 0)
			return;
		_templateClock += dt;
		var now = _templateClock;
		for (var index = 0; index < Config.TemplateModifiers.Count; index++)
		{
			var modifier = Config.TemplateModifiers[index];
			var inside = now >= modifier.MinTime && now <= modifier.MaxTime;
			var run = false;
			switch (modifier.Type)
			{
				case "once":
					run = !_templateDone.Contains(index) && ((modifier.MinTime == 0 && modifier.MaxTime == 0) || inside);
					if (run)
						_templateDone.Add(index);
					break;
				case "range":
					run = true;
					break;
				case "impulse":
					if (!_nextTemplate.TryGetValue(index, out var next))
						next = modifier.MinTime;
					run = now >= next;
					if (run)
						next = now + Math.Max(0, ParticleRandom.Between(modifier.MinTime, modifier.MaxTime));
					_nextTemplate[index] = next;
					break;
			}
			if (!run)
				continue;
			foreach (var template in Config.Particles.Where(template => template.Shows))
				Modify(template, modifier, now, dt);
		}
	}

	private static void Modify(ParticleTemplate template, ParticleModifier modifier, double now, double dt)
	{
		if (modifier.Type == "range")
		{
			if (modifier.Ramp(now, dt) is { } ramp)
				template.Set(ramp.Change.Attribute, ramp.Change.Operation, ramp.Value);
			return;
		}
		foreach (var change in modifier.Changes())
			template.Set(change.Attribute, change.Operation, ParticleRandom.Between(change.MinVal, change.MaxVal));
	}

	private bool Clip(Particle particle)
	{
		if (Config.NoClipping)
			return true;
		double[] box = Config.ClippingBox is { } custom ? [.. custom] : [-64, -64, -64, 64, 64, 64];
		if (Config.ClipToScreen)
		{
			box[0] = -ScreenW / 32 - X;
			box[1] = -ScreenH / 32 - Y;
			box[3] = ScreenW / 32 - X;
			box[4] = ScreenH / 32 - Y;
		}
		var x = particle.X;
		var y = particle.Y;
		if (!Config.AttachPosition)
		{
			x -= X;
			y -= Y;
		}
		if (particle.Z < box[2] || particle.Z >= box[5])
			return false;
		var padX = Math.Max(0.5, Math.Abs(particle.CurZoom * particle.StretchX) * 0.5);
		var padY = Math.Max(0.5, Math.Abs(particle.CurZoom * particle.StretchY) * 0.5);
		if (x + padX >= box[0] && x - padX < box[3] && y + padY >= box[1] && y - padY < box[4])
			return true;
		var width = box[3] - box[0];
		var height = box[4] - box[1];
		if (!Config.WrapToClippingBox || width <= 0 || height <= 0)
			return false;
		particle.X -= Math.Floor((x - box[0]) / width) * width;
		particle.Y -= Math.Floor((y - box[1]) / height) * height;
		return true;
	}

	/// <summary>Makes the drop emitter's particles where a particle ended; the preview has no water, so the water emitter stays idle.</summary>
	private void DropAt(Particle particle)
	{
		if (Config.Drop is null)
			return;
		_drop ??= new ParticleSystem(Config.Drop, X, Y);
		var at = new[] { particle.X, particle.Y, particle.Z };
		if (Config.AttachPosition)
		{
			at[0] += X;
			at[1] += Y;
		}
		_drop.EmitBurst(at);
	}

	/// <summary>Makes one burst at the emitter, or at a world position.</summary>
	private void EmitBurst(double[]? at)
	{
		if (at is null && _delay > 0 && _delay <= 0.05)
		{
			var over = Particles.Count + Math.Min(Config.NrofParticles, Config.MaxParticles) - Config.MaxParticles;
			if (over > 0)
				Particles.RemoveRange(0, Math.Min(over, Particles.Count));
		}
		var count = Math.Min(Config.NrofParticles, Config.MaxParticles - Particles.Count);
		var types = new List<int>();
		for (var index = 0; index < Math.Max(1, Math.Min(Config.ParticleTypes, Config.Particles.Count)) && index < Config.Particles.Count; index++)
			if (Config.Particles[index].Shows)
				types.Add(index);
		if (types.Count == 0)
			return;
		var scale = Scale();
		var offset = Config.Offset;
		double[] shift = [X, Y, 0];
		if (at is not null)
			shift = [.. at];
		if (Config.AttachPosition)
		{
			shift[0] -= X;
			shift[1] -= Y;
		}
		else if (Config.EmitAtTerrainHeight)
		{
			shift[2] = 0;
		}
		for (var made = 0; made < count; made++)
		{
			var template = Config.Particles[types[ParticleRandom.Below(types.Count)]];
			var particle = new Particle(template)
			{
				Life = template.Lifetime,
				X = offset[0] * scale + shift[0] + template.Offset[0],
				Y = offset[1] * scale + shift[1] + template.Offset[1],
				Z = offset[2] * scale + shift[2] + template.Offset[2],
				CurZoom = template.Zoom,
				CurAlpha = template.Alpha,
				CurRed = template.Red,
				CurGreen = template.Green,
				CurBlue = template.Blue,
				CurRotation = template.Rotation,
			};
			if (particle.Life <= 0)
				particle.Life = 1;
			particle.UpdateVelocity();
			if (template.HasMove.Any(set => set))
			{
				double[] velocity = [particle.VX, particle.VY, particle.VZ];
				for (var axis = 0; axis < 3; axis++)
					if (template.HasMove[axis])
						velocity[axis] = template.Move[axis];
				particle.MoveTo(velocity[0], velocity[1], velocity[2]);
			}
			for (var index = 0; index < Config.Modifiers.Count; index++)
			{
				var modifier = Config.Modifiers[index];
				if (!modifier.IsGlobal && modifier.Type is "once" or "impulse")
					particle.Fire(index, modifier, 0, scale);
			}
			if (Config.AutoRotation)
				particle.AutoRotate();
			if (template.Sound != "" && _heard.Count < 32)
			{
				var names = template.Sound.Split(',');
				_heard.Add(names[ParticleRandom.Below(names.Length)].Trim());
			}
			Particles.Add(particle);
		}
	}
}
