using System.Collections.Generic;
using System.IO;
using System;

namespace Alpaxis.Forge.Engine.Adventure;

/// <summary>A sound that is loaded under a name.</summary>
public sealed class LoadedSound
{
    public string Name = "", Key = "";
    public int Handle;
    public bool Playing;
    public int Position;
}

/// <summary>What the sound list asks of the system's audio.</summary>
public interface IAudioDevices
{
    void Stop(int handle);
    void Close(int handle);
    void ReleaseStream(int stream);
    string? InputName(int index);
    string? OutputName(int index);
    int AuxiliaryCount { get; }
    bool AuxiliaryHasVolume(int device);
    void SetAuxiliaryVolume(int device, ushort left, ushort right);
}

/// <summary>The game's loaded sounds and the audio devices.</summary>
public static class AudioRegistry
{
    private const double Percent = 100;
    private const int FullVolume = 0xFFFF;
    private const string DefaultDevice = "Default";

    private static int Find(IList<LoadedSound> sounds, string name, Func<string, string> clean)
    {
        string wanted = clean(clean(name));
        for (int sound = 0; sound < sounds.Count; sound++)
            if (clean(sounds[sound].Key) == wanted) return sound;
        return -1;
    }

    /// <summary>Stops the sound with the name (original 0x524120).</summary>
    public static void Stop(IAudioDevices devices, IList<LoadedSound> sounds, string name, Func<string, string> clean)
    {
        int at = Find(sounds, name, clean);
        if (at < 0) return;
        devices.Stop(sounds[at].Handle);
        sounds[at].Playing = false;
        sounds[at].Position = 0;
    }

    /// <summary>Closes the sound with the name and forgets it (original 0x5241D4).</summary>
    public static void Remove(IAudioDevices devices, IList<LoadedSound> sounds, string name, Func<string, string> clean)
    {
        int at = Find(sounds, name, clean);
        if (at < 0) return;
        devices.Close(sounds[at].Handle);
        sounds.RemoveAt(at);
    }

    /// <summary>Sets every auxiliary device that has a volume to the percentage, both sides alike (original 0x5242AC).</summary>
    public static void SetAuxiliaryVolume(IAudioDevices? devices, int percent)
    {
        if (devices is null) return;
        ushort level = (ushort)Math.Round(percent * FullVolume / Percent);
        for (int device = 0; device < devices.AuxiliaryCount; device++)
            if (devices.AuxiliaryHasVolume(device)) devices.SetAuxiliaryVolume(device, level, level);
    }

    private static List<string> Names(List<string> names, Func<int, string?> name)
    {
        for (int device = 0; name(device) is { } found; device++) names.Add(found);
        return names;
    }

    /// <summary>The capture devices, led by the default one (original 0x5239BC).</summary>
    public static List<string> Inputs(IAudioDevices devices) => Names(new List<string> { DefaultDevice }, devices.InputName);

    /// <summary>The playback devices (original 0x523A48).</summary>
    public static List<string> Outputs(IAudioDevices devices) => Names(new List<string>(), devices.OutputName);

    /// <summary>The voice stream with the name (original 0x523AB8).</summary>
    public static LoadedSound? FindStream(IEnumerable<LoadedSound> streams, string name)
    {
        foreach (LoadedSound stream in streams)
            if (stream.Name == name) return stream;
        return null;
    }

    /// <summary>Releases the named voice stream's buffer (original 0x523B3C).</summary>
    public static void ReleaseStream(IAudioDevices devices, IEnumerable<LoadedSound> streams, string name)
    {
        if (FindStream(streams, name) is not { Position: not 0 } stream) return;
        devices.ReleaseStream(stream.Position);
        stream.Position = 0;
    }
}

/// <summary>The media player that loops the level's MIDI music.</summary>
public interface IMidiPlayer
{
    bool Busy { get; }
    void Stop();
    void ClearRange();
    bool Playing { get; }
    void Close();
    void Rewind(bool wait);
    void Play();
}

/// <summary>A music stream of one of the two playback libraries.</summary>
public interface IMusicStream
{
    void Free();
}

/// <summary>Stopping, looping and naming the game's music and sounds.</summary>
public static class MusicControl
{
    private const int LoopDelay = 200, ManyProcessorUnits = 6, FewProcessorUnits = 2;
    private const string SoundFolder = "sounds";

    /// <summary>Stops the music player and closes it when it stays open (original 0x5227C4).</summary>
    public static void StopMidi(IMidiPlayer? player)
    {
        if (player is null) return;
        player.Stop();
        player.ClearRange();
        if (player.Playing) player.Close();
    }

    /// <summary>Frees the music stream (original 0x522834).</summary>
    public static void StopStream(ref IMusicStream? stream)
    {
        stream?.Free();
        stream = null;
    }

    /// <summary>Stops both kinds of music (original 0x522894).</summary>
    public static void StopAll(IMidiPlayer? player, ref IMusicStream? stream)
    {
        StopMidi(player);
        StopStream(ref stream);
    }

    /// <summary>Restarts finished music once enough ticks have passed (original 0x5228A0).</summary>
    public static void Loop(IMidiPlayer? player, ref int ticks)
    {
        if (player is null || ticks < LoopDelay || player.Busy) return;
        ticks = 0;
        player.Rewind(true);
        player.Play();
    }

    /// <summary>The voice quality to record with: none without a microphone, the chosen one, or one that suits the processor (original 0x5226E0).</summary>
    public static int VoiceQuality(bool microphone, int chosen, Func<int> processorUnits)
    {
        if (!microphone) return 0;
        if (chosen >= 0) return chosen;
        int units = processorUnits();
        return units > ManyProcessorUnits ? 2 : units > FewProcessorUnits ? 1 : 0;
    }

    /// <summary>The lower case file name a sound is known by (original 0x522910).</summary>
    public static string SoundKey(string path) => path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1).ToLowerInvariant();

    /// <summary>The file of a sound in the game's folder (original 0x522998, 0x522A50).</summary>
    public static string SoundPath(string gameFolder, string name) => Path.Combine(gameFolder, SoundFolder, name);

    /// <summary>Frees the cached levels that are neither the current one nor listed by any player's level (original 0x5166CC).</summary>
    public static void DropUnusedLevels<T>(IList<T> cached, T? current, IReadOnlyList<IReadOnlyList<T>> used, Action<T> free) where T : class
    {
        for (int at = cached.Count - 1; at >= 0; at--)
        {
            T level = cached[at];
            if (ReferenceEquals(level, current)) continue;
            bool wanted = false;
            foreach (IReadOnlyList<T> list in used)
                foreach (T item in list) wanted |= ReferenceEquals(item, level);
            if (wanted) continue;
            cached.RemoveAt(at);
            free(level);
        }
    }
}

/// <summary>A loaded sound effect; a looping one keeps its channel.</summary>
public sealed class SoundSample
{
    public SoundSample(string file) => File = file;
    public string File { get; }
    public object? Data { get; set; }
    public int Channel { get; set; }
    public bool Looping { get; set; }
}

/// <summary>The players of effects, streamed music and midi.</summary>
public interface IAudioOutput
{
    bool Exists(string file);
    bool Online { get; }
    void Request(string file);
    void Used(string file);
    bool ReverseStereo { get; }
    int MidiVolume { get; }
    int Mp3Volume { get; }
    int RadioVolume { get; }
    int SoundVolume { get; }
    bool HasMidiPlayer { get; }
    string MidiFile { get; }
    bool MidiStopped { get; }
    void PlayMidi(string file);
    void StopMidi();
    bool HasStream { get; }
    void StopStream();
    void PlayStream(string file, bool address, int volume);
    object Load(string file);
    int Start(SoundSample sample, int volume, int pan, bool loop);
    void Adjust(int channel, int volume, int pan);
}

/// <summary>Playing a sound at a place in the world.</summary>
public sealed class PlacedSound
{
    private const double PanPerTile = 5, MiddleX = 1.5, MiddleY = 2, Fade = 1.5, Full = 100;
    private readonly List<SoundSample> _samples = new();

    /// <summary>The music last started.</summary>
    public string Current { get; private set; } = "";

    /// <summary>Pan from -100 to 100 and loudness: a volume below one sets the loudness itself, otherwise distance from the player's middle fades it (original 0x522B0C).</summary>
    public static (int Pan, int Loudness) Place(double x, double y, double playerX, double playerY, double volume)
    {
        int pan = Math.Clamp((int)Math.Round((x - playerX) * PanPerTile), -100, 100);
        double across = playerX + MiddleX - x, down = playerY + MiddleY - y;
        double loud = volume >= 1 ? Full - Math.Sqrt(across * across + down * down) * Fade : (1 - volume) * Full;
        return (pan, Math.Max(0, (int)Math.Round(loud)));
    }

    /// <summary>Plays a file, a leading "+" looping it and an address streaming it: midi goes to the midi player, other music to the stream unless already playing, and waves to cached samples; a missing file is asked for online (original 0x522B0C).</summary>
    public void Play(IAudioOutput output, string name, (int Pan, int Loudness) place)
    {
        bool loop = name.StartsWith('+');
        if (loop) name = name[1..];
        bool address = name.Contains("://", StringComparison.Ordinal);
        if (!address)
        {
            name = name.ToLowerInvariant();
            if (name.Length == 0) return;
            if (!output.Exists(name))
            {
                if (output.Online) output.Request(name);
                return;
            }
            if (output.Online) output.Used(name);
        }
        int pan = output.ReverseStereo ? -place.Pan : place.Pan;
        try
        {
            string extension = Path.GetExtension(name);
            if (extension != ".wav" || address) Music(output, name, extension, address);
            else Effect(output, name, pan, place.Loudness, loop);
        }
        catch (Exception) { }
    }

    private void Music(IAudioOutput output, string name, string extension, bool address)
    {
        if (extension == ".mid")
        {
            if (output.MidiVolume <= 0) return;
            if (output.HasMidiPlayer && (name != output.MidiFile || output.MidiStopped))
            {
                output.StopStream();
                Current = name;
                output.PlayMidi(name);
                return;
            }
        }
        output.StopMidi();
        if (output.HasStream && (address ? Current == name : MusicControl.SoundKey(Current) == MusicControl.SoundKey(name))) return;
        output.StopStream();
        int volume = address ? output.RadioVolume : output.Mp3Volume;
        if (volume <= 0) return;
        output.PlayStream(name, address, volume);
        Current = name;
    }

    private void Effect(IAudioOutput output, string name, int pan, int loudness, bool loop)
    {
        if (output.SoundVolume <= 0) return;
        string key = MusicControl.SoundKey(name);
        SoundSample? sample = _samples.Find(item => MusicControl.SoundKey(item.File) == key);
        if (sample is null)
        {
            sample = new SoundSample(name) { Data = output.Load(name) };
            _samples.Add(sample);
        }
        int volume = (int)Math.Round(loudness * output.SoundVolume / Full);
        if (sample.Looping)
        {
            output.Adjust(sample.Channel, volume, pan);
            return;
        }
        int channel = output.Start(sample, volume, pan, loop);
        if (channel != 0 && loop) (sample.Looping, sample.Channel) = (true, channel);
    }
}

/// <summary>A loaded sound and whether it is held over level changes.</summary>
public sealed class PlayingSound
{
    public int Handle { get; init; }
    public bool Held { get; set; }
    public int Position { get; set; }
}

/// <summary>Silencing the loaded sounds.</summary>
public static class PlayingSounds
{
    /// <summary>Stops and rewinds every sound, sparing held ones when asked to (original 0x5240D4).</summary>
    public static void Stop(IEnumerable<PlayingSound> sounds, bool spareHeld, Action<int> stop)
    {
        foreach (PlayingSound sound in sounds)
        {
            if (spareHeld && sound.Held) continue;
            stop(sound.Handle);
            sound.Held = false;
            sound.Position = 0;
        }
    }
}

/// <summary>Releasing everything the sound system holds.</summary>
public static class SoundRelease
{
    /// <summary>Frees the capture buffers and device, waits for the mixer, frees every loaded sample and empties the list, then the 3D buffer, listener and last buffer (original 0x523FDC).</summary>
    public static void Run<TSample>(Action freeInputBuffers, Action closeCapture, Action stopMixer, IList<TSample> samples, Action<TSample> free, Action freeStream, Action freeListener, Action freeOutputBuffer)
    {
        freeInputBuffers();
        closeCapture();
        stopMixer();
        foreach (TSample sample in samples) free(sample);
        samples.Clear();
        freeStream();
        freeListener();
        freeOutputBuffer();
    }
}

/// <summary>The sound library that mixes effects and music.</summary>
public interface ISoundMixer
{
    bool Open(int frequency, int bufferSize);
    void Start();
    void SetStream(int stream, int volume);
}

/// <summary>The hidden media player used for MIDI music.</summary>
public interface IMidiHost
{
    void Create();
}

/// <summary>Starting the sound outputs when their volumes ask for them, and applying volumes.</summary>
public static class SoundStartup
{
    private const int HighRate = 44100, LowRate = 22050, Buffer = 160, WebStream = 3;

    /// <summary>Opens the mixer when any volume is above zero, at the high rate or else the low one (original 0x5225C0).</summary>
    public static bool OpenMixer(ISoundMixer mixer, params int[] volumes)
    {
        if (Array.TrueForAll(volumes, volume => volume <= 0)) return false;
        if (!mixer.Open(HighRate, Buffer) && !mixer.Open(LowRate, Buffer)) return false;
        mixer.Start();
        return true;
    }

    /// <summary>Makes the MIDI player once when music is audible and sets the auxiliary volume (original 0x5224D4).</summary>
    public static void OpenMidi(int musicVolume, bool exists, IMidiHost host, Action<int> auxiliaryVolume)
    {
        if (musicVolume <= 0) return;
        if (!exists) host.Create();
        auxiliaryVolume(musicVolume);
    }

    /// <summary>Stops all music and frees the MIDI player (original 0x5225A0).</summary>
    public static void CloseMidi(bool exists, Action stopMusic, Action free)
    {
        if (!exists) return;
        stopMusic();
        free();
    }

    /// <summary>Brings sound in line with the options: music and effects stop when their volumes are off, and the flag mirrors its option when the device check fails (original 0x4DA63C).</summary>
    public static void OptionsChanged(int musicVolume, int effectVolume, Action prepare, Action stopMusic, Action stopEffects, Action apply, Func<bool> deviceReady, Action<bool> setFlag, bool option)
    {
        prepare();
        if (musicVolume <= 0) stopMusic();
        if (effectVolume <= 0) stopEffects();
        apply();
        if (!deviceReady()) setFlag(!option);
    }

    /// <summary>After the volumes change: the MIDI player follows the music volume, and the mixer opens with the stream re-levelled or everything closes (original 0x522740).</summary>
    public static void VolumesChanged(int midiVolume, int soundVolume, int trackedVolume, bool anyMixed, ISoundMixer mixer, int stream, int kind, Action openMidi, Action closeMidi, Action openMixer, Action closeMixer)
    {
        (midiVolume > 0 ? openMidi : closeMidi)();
        if (!anyMixed)
        {
            closeMixer();
            return;
        }
        openMixer();
        if (stream != 0) mixer.SetStream(stream, kind == WebStream ? trackedVolume : soundVolume);
    }

    /// <summary>Applies the radio volume to a playing web stream, music named by an address with :// (original 0x522690).</summary>
    public static void ApplyTracked(ISoundMixer mixer, int stream, int kind, int volume)
    {
        if (stream != 0 && kind == WebStream) mixer.SetStream(stream, volume);
    }

    /// <summary>Applies the sound volume to a playing stream of any other kind (original 0x5226B8).</summary>
    public static void ApplySampled(ISoundMixer mixer, int stream, int kind, int volume)
    {
        if (stream != 0 && kind != WebStream) mixer.SetStream(stream, volume);
    }
}

/// <summary>Turning left and right loudness into device and stream settings.</summary>
public static class StereoVolume
{
    private const double Full = 65535;

    /// <summary>The auxiliary device word, left in the low half, scaled by a volume out of 100 (original 0x524350).</summary>
    public static uint Device(double left, double right, int volume, bool swapped)
    {
        if (swapped) (left, right) = (right, left);
        return (ushort)Math.Round(Full * left * volume / 100) | ((uint)(ushort)Math.Round(Full * right * volume / 100) << 16);
    }

    /// <summary>The stream volume from 0 to 100 and balance from -100 to 100 (original 0x524350).</summary>
    public static (int Volume, int Pan) Stream(double left, double right, int scale, bool swapped)
    {
        if (swapped) (left, right) = (right, left);
        int pan = right > left ? (int)Math.Round(100 - left / right * 100) : left > right ? (int)Math.Round(right / left * 100 - 100) : 0;
        double level = (pan + 100) * right / 200 + (100 - pan) * left / 200;
        return (Math.Clamp((int)Math.Round(scale * level), 0, 100), pan);
    }
}

/// <summary>The music stream's times in seconds and the voice encoder's setting.</summary>
public static class StreamClock
{
    private const int EncoderRate = 4000;

    /// <summary>The stream's position, zero without a stream (original 0x52450C).</summary>
    public static double Position(int stream, Func<int, long> position, Func<int, long, double> seconds) => stream == 0 ? 0 : seconds(stream, position(stream));

    /// <summary>The stream's length, zero without a stream (original 0x524548).</summary>
    public static double Length(int stream, Func<int, long> length, Func<int, long, double> seconds) => stream == 0 ? 0 : seconds(stream, length(stream));

    /// <summary>Remakes the voice encoder when the quality option changes what it was made with (original 0x523814).</summary>
    public static void QualityChanged(int quality, ref int setting, ref int encoder, Action<int> free, Func<int, int, int> create)
    {
        int wanted = (100 - quality) * 10;
        if (wanted == setting) return;
        if (encoder != 0) free(encoder);
        setting = wanted;
        encoder = create(EncoderRate, setting);
    }
}

/// <summary>One speaker's decoded voice waiting to be played (original 0x523BA0, 0x523E9C).</summary>
public sealed class VoiceBuffer
{
    private const int LeadIn = 3200;
    private readonly object _gate = new();
    private byte[] _data = Array.Empty<byte>();

    public int Length { get { lock (_gate) return _data.Length; } }

    /// <summary>Appends decoded bytes; an empty buffer first gets a stretch of silence (original 0x523D5C).</summary>
    public void Append(ReadOnlySpan<byte> decoded)
    {
        if (decoded.Length == 0) return;
        lock (_gate)
        {
            int held = _data.Length > 0 ? _data.Length : LeadIn;
            Array.Resize(ref _data, held + decoded.Length);
            decoded.CopyTo(_data.AsSpan(held));
        }
    }

    /// <summary>Moves as much as fits into the player's block and returns the count (original 0x523C2C).</summary>
    public int Read(Span<byte> block)
    {
        lock (_gate)
        {
            int count = Math.Min(block.Length, _data.Length);
            _data.AsSpan(0, count).CopyTo(block);
            _data = _data.AsSpan(count).ToArray();
            return count;
        }
    }
}

/// <summary>Cuts recorded 16 bit samples into blocks for sending.</summary>
public sealed class VoiceCapture
{
    private const int Capacity = 100000;
    private const double MeterScale = 1024;
    private readonly byte[] _held = new byte[Capacity];
    private int _used, _samples, _codec = -1;

    /// <summary>Queues every full block with its codec and reports each block's mean loudness; a recording that would overflow starts over (original 0x523698).</summary>
    public void Record(ReadOnlySpan<byte> data, int codec, Func<int, int> blockSamples, VoiceQueue queue, Action<int>? meter)
    {
        if (data.Length == 0 || data.Length > Capacity) return;
        if (_codec < 0) (_codec, _samples) = (codec, blockSamples(codec));
        if (_used + data.Length > Capacity) _used = 0;
        data.CopyTo(_held.AsSpan(_used));
        _used += data.Length;
        while (_samples > 0 && _samples * 2 <= _used)
        {
            int size = _samples * 2;
            queue.Add(_held.AsSpan(0, size), _codec);
            if (meter is not null)
            {
                long sum = 0;
                for (int at = 0; at < size; at += 2) sum += Math.Abs((int)BitConverter.ToInt16(_held, at));
                meter((int)Math.Round(sum * 100.0 / _samples / MeterScale));
            }
            _used -= size;
            _held.AsSpan(size, _used).CopyTo(_held);
            if (_codec != codec) (_codec, _samples) = (codec, blockSamples(codec));
        }
    }
}

/// <summary>One captured block of voice and the tag sent with it.</summary>
public sealed record VoicePacket(byte[] Data, int Tag);

/// <summary>The locked queue of voice blocks between capture and sending (original 0x523250, 0x523280).</summary>
public sealed class VoiceQueue
{
    private readonly Queue<VoicePacket> _packets = new();

    /// <summary>Queues a copy of a block that has any bytes (original 0x5232C0).</summary>
    public void Add(ReadOnlySpan<byte> data, int tag)
    {
        if (data.Length == 0) return;
        VoicePacket packet = new(data.ToArray(), tag);
        lock (_packets) _packets.Enqueue(packet);
    }

    /// <summary>Takes the oldest block, if any (original 0x52335C).</summary>
    public VoicePacket? Take()
    {
        lock (_packets) return _packets.TryDequeue(out VoicePacket? packet) ? packet : null;
    }

    /// <summary>Drops every queued block (original 0x5233DC).</summary>
    public void Clear()
    {
        lock (_packets) _packets.Clear();
    }
}

/// <summary>Incoming voice, kept in one buffer per speaker.</summary>
public sealed class VoiceReceiver
{
    private const int Limit = 32000;
    private const string Own = "***micro***";

    public long Received { get; private set; }
    public Dictionary<string, VoiceBuffer> Speakers { get; } = new();

    /// <summary>Counts the bytes, then queues them for the speaker unless voice is off, they are ignored, decoding is unavailable or too much is waiting; no speaker name means the own microphone (original 0x523EE0).</summary>
    public void Receive(ReadOnlySpan<byte> data, int volume, string? speaker, bool ignored, Func<bool> decoderReady, Action prepare, Func<ReadOnlyMemory<byte>, byte[]> decode)
    {
        Received += data.Length;
        if (volume <= 0 || data.Length == 0 || ignored || !decoderReady()) return;
        prepare();
        string name = speaker ?? Own;
        if (!Speakers.TryGetValue(name, out VoiceBuffer? buffer)) Speakers[name] = buffer = new VoiceBuffer();
        else if (buffer.Length + data.Length >= Limit) return;
        buffer.Append(decode(data.ToArray()));
    }
}

/// <summary>What decides and carries out sending recorded voice.</summary>
public interface IVoiceSender
{
    void Filter(byte[] data, int samples);
    bool AlwaysListening { get; }
    bool OptionsShowing { get; }
    bool ByVolume { get; }
    bool DetectsSpeech(byte[] data, int samples);
    bool KeyModeActive { get; }
    bool KeyBlocked { get; }
    bool KeyDown { get; }
    void ChooseCodec(int codec);
    byte[] Encode(byte[] data, int samples);
    bool Online { get; }
    void Send(byte[] encoded);
    void PlayLocally(byte[] encoded);
    void Indicate(int color);
}

/// <summary>Sending the queued voice blocks.</summary>
public sealed class VoiceSending
{
    private const int Hold = 10, Talking = 0x008000, Silent = 0x0000FF;
    private int _codec = -1;

    /// <summary>Blocks left before the talk indicator lapses, and the encoded bytes so far.</summary>
    public int Holding { get; private set; }
    public long Encoded { get; private set; }

    /// <summary>Filters each queued block and, when speech or the talk key says so, encodes it, sends it online and plays it back offline or with the options open; a failed block is dropped (original 0x523430).</summary>
    public void Run(VoiceQueue queue, IVoiceSender sender)
    {
        while (queue.Take() is { } packet)
        {
            try
            {
                int samples = packet.Data.Length / 2;
                sender.Filter(packet.Data, samples);
                bool talking = (sender.AlwaysListening || sender.OptionsShowing) && (sender.ByVolume ? sender.DetectsSpeech(packet.Data, samples) : sender.KeyModeActive && !sender.KeyBlocked && sender.KeyDown);
                if (talking)
                {
                    if (packet.Tag != _codec) sender.ChooseCodec(_codec = packet.Tag);
                    byte[] encoded = sender.Encode(packet.Data, samples);
                    try
                    {
                        if (sender.Online) sender.Send(encoded);
                        if (!sender.Online || sender.OptionsShowing) sender.PlayLocally(encoded);
                    }
                    catch (Exception) { }
                    Holding = Hold;
                    Encoded += encoded.Length;
                }
                if (sender.OptionsShowing) sender.Indicate(talking ? Talking : Silent);
            }
            catch (Exception) { }
        }
    }

    /// <summary>With a voice port open, sends the block behind a "=" mark to every listener, restarting each one's hold (original 0x548B44).</summary>
    public static void Broadcast<T>(int port, ReadOnlySpan<byte> encoded, IEnumerable<T> listeners, Action<T> hold, Action<T, byte[]> send)
    {
        if (port == 0) return;
        byte[] message = new byte[encoded.Length + 1];
        message[0] = (byte)'=';
        encoded.CopyTo(message.AsSpan(1));
        foreach (T listener in listeners)
        {
            hold(listener);
            send(listener, message);
        }
    }
}
