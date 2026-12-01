using GPR202_A3.Debugging;
using GPR202_A3.Loading;
using OpenTK.Audio.OpenAL;

namespace GPR202_A3.Audio
{
    /// <summary>
    /// Plays the game's sounds with OpenAL. Each .wav is loaded once into a buffer (the sound data),
    /// and played through a source (the thing that plays it). One-shots share a small pool of sources,
    /// so nothing is created while the game runs (if they're all busy, the oldest is reused);
    /// looping sounds each get their own source,
    /// so they can be stopped, paused and re-pitched by name.
    /// Everything is 2D: the action always happens right in front of the camera.
    /// If OpenAL can't start (e.g. OpenAL32.dll is missing on Windows), it logs a warning and every call does nothing.
    /// </summary>
    internal class AudioManager
    {
        #region Constants
        // Every sound's files and settings
        private static readonly Dictionary<Sound, SoundSettings> SoundTable = new()
        {
            [Sound.Music] = new SoundSettings { Files = ["Audio/PlaneSong.wav"], Volume = 0.5f, Looping = true },
            [Sound.Engine] = new SoundSettings { Files = ["Audio/VehicleSFXLoop.wav"], Volume = 0.35f, Looping = true },
            [Sound.WarningBeep] = new SoundSettings { Files = ["Audio/WarningBeep.wav"], Volume = 0.6f, Looping = true },
            [Sound.BalloonPop] = new SoundSettings
            {
                Files = ["Audio/BalloonPop1.wav", "Audio/BalloonPop2.wav", "Audio/BalloonPop3.wav"],
                Volume = 0.9f, PitchVariation = 0.05f
            },
            [Sound.Explosion] = new SoundSettings { Files = ["Audio/ExplosionSFX.wav"], Volume = 0.6f },
            [Sound.WinSting] = new SoundSettings { Files = ["Audio/WinSting.wav"], Volume = 0.8f },
            [Sound.LoseSting] = new SoundSettings { Files = ["Audio/LoseSting.wav"], Volume = 0.8f }
        };

        // How many one-shots can play at once (more than this and the oldest one is cut off)
        private const int ONESHOTPOOLSIZE = 8;

        // Master volume when not muted
        private const float MASTERVOLUME = 1f;
        private const float MUTEDVOLUME = 0f;

        // Ends the (empty) list of context settings, as OpenAL expects
        private const int ATTRIBUTELISTEND = 0;

        // Bytes in a kilobyte, for the load log
        private const int KILOBYTE = 1024;
        #endregion

        #region Public Fields
        /// <summary>
        /// Whether audio is working (false if OpenAL couldn't start).
        /// </summary>
        public bool Available { get; }
        
        /// <summary>
        /// Mutes everything (the M key). The sounds keep playing silently, so unmuting picks up where they are.
        /// </summary>
        public bool Muted
        {
            get => _muted;
            set
            {
                _muted = value;
                if (!Available)
                    return;

                foreach (int source in AllSources())
                    ApplyGain(source);
            }
        }
        #endregion

        #region Private Fields
        private readonly ALDevice _device;
        private readonly ALContext _context;

        // Each sound's buffers (more than one = variants picked at random)
        private readonly Dictionary<Sound, List<int>> _buffers = new();

        // One source per looping sound, and the shared one-shot sources
        private readonly Dictionary<Sound, int> _loopSources = new();
        private readonly int[] _oneShotSources = new int[ONESHOTPOOLSIZE];

        // When each pool source last started, so a full pool reuses the one that's been playing longest
        private readonly long[] _startedAt = new long[ONESHOTPOOLSIZE];

        // Sources PauseAll paused, so ResumeAll only resumes those (and not music a sting paused)
        private readonly List<int> _pausedByPauseAll = new();

        // Each source's volume before muting, so unmuting can put it back
        private readonly Dictionary<int, float> _gains = new();
        
        private readonly Random _random = new();
        private bool _muted;
        #endregion

        #region Constructors
        /// <summary>
        /// Constructor that opens the default audio device, loads every sound and makes the sources.
        /// </summary>
        public AudioManager()
        {
            try
            {
                _device = ALC.OpenDevice(null);
                if (_device == ALDevice.Null)
                {
                    Log.Warning("Audio: no audio device found, so the game will be silent");
                    return;
                }

                _context = ALC.CreateContext(_device, new[] { ATTRIBUTELISTEND });
                ALC.MakeContextCurrent(_context);
            }
            catch (DllNotFoundException)
            {
                // On Windows this means OpenAL32.dll isn't next to the .exe
                Log.Warning("Audio: OpenAL isn't installed, so the game will be silent");
                return;
            }

            Available = true;
            int totalBytes = LoadSounds();

            // The one-shot pool, made once and reused
            AL.GenSources(_oneShotSources);
            
            CheckALError("AudioManager");
            Log.Info($"Audio: {_buffers.Count} sounds ({totalBytes / KILOBYTE} KB), {ONESHOTPOOLSIZE} one-shot sources");
        }
        #endregion

        #region Public API
        /// <summary>
        /// Plays a sound once, on a free source from the pool. If every source is busy, the one that's been
        /// playing longest is cut off and reused, so a new sound (like the win sting) is never lost.
        /// </summary>
        /// <param name="sound">The sound (if it has variants, a random one plays).</param>
        /// <param name="volume">Scales the sound's own volume.</param>
        /// <param name="pitch">Playback speed (1 = normal, 2 = an octave up and twice as fast).</param>
        public void PlayOneShot(Sound sound, float volume = 1f, float pitch = 1f)
        {
            if (!Available || !_buffers.TryGetValue(sound, out List<int>? variants))
                return;

            int index = FindFreeSource();
            int source = _oneShotSources[index];
            _startedAt[index] = Environment.TickCount64;
            AL.SourceStop(source);

            SoundSettings settings = SoundTable[sound];
            float variation = settings.PitchVariation * (2f * (float)_random.NextDouble() - 1f);

            AL.Source(source, ALSourcei.Buffer, variants[_random.Next(variants.Count)]);
            SetGain(source, settings.Volume * volume);
            AL.Source(source, ALSourcef.Pitch, pitch + variation);
            AL.SourcePlay(source);
        }

        /// <summary>
        /// Starts a looping sound from the beginning. Does nothing if it's already playing.
        /// </summary>
        /// <param name="sound">The looping sound.</param>
        /// <param name="volume">Scales the sound's own volume.</param>
        /// <param name="pitch">Playback speed (1 = normal).</param>
        public void PlayLooping(Sound sound, float volume = 1f, float pitch = 1f)
        {
            if (!TryGetLoopSource(sound, out int source) || IsPlaying(sound))
                return;

            SetGain(source, SoundTable[sound].Volume * volume);
            AL.Source(source, ALSourcef.Pitch, pitch);
            AL.SourceRewind(source);
            AL.SourcePlay(source);
        }

        /// <summary>
        /// Stops a looping sound. Does nothing if it isn't playing.
        /// </summary>
        public void Stop(Sound sound)
        {
            if (TryGetLoopSource(sound, out int source))
                AL.SourceStop(source);
        }

        /// <summary>
        /// Pauses a looping sound, so Resume carries on from the same spot.
        /// </summary>
        public void Pause(Sound sound)
        {
            if (TryGetLoopSource(sound, out int source) && GetState(source) == ALSourceState.Playing)
                AL.SourcePause(source);
        }

        /// <summary>
        /// Resumes a paused looping sound. Does nothing unless it's paused.
        /// </summary>
        public void Resume(Sound sound)
        {
            if (TryGetLoopSource(sound, out int source) && GetState(source) == ALSourceState.Paused)
                AL.SourcePlay(source);
        }

        /// <summary>
        /// Whether a looping sound is playing.
        /// </summary>
        public bool IsPlaying(Sound sound) =>
            TryGetLoopSource(sound, out int source) && GetState(source) == ALSourceState.Playing;

        /// <summary>
        /// Changes a looping sound's pitch while it plays (the engine uses this every frame).
        /// </summary>
        public void SetPitch(Sound sound, float pitch)
        {
            if (TryGetLoopSource(sound, out int source))
                AL.Source(source, ALSourcef.Pitch, pitch);
        }

        /// <summary>
        /// Changes a looping sound's volume while it plays (scales its own volume).
        /// </summary>
        public void SetVolume(Sound sound, float volume)
        {
            if (TryGetLoopSource(sound, out int source))
                SetGain(source, SoundTable[sound].Volume * volume);
        }

        /// <summary>
        /// Pauses everything that's playing (when the window loses focus).
        /// </summary>
        public void PauseAll()
        {
            if (!Available)
                return;

            _pausedByPauseAll.Clear();
            foreach (int source in AllSources())
            {
                if (GetState(source) != ALSourceState.Playing)
                    continue;

                AL.SourcePause(source);
                _pausedByPauseAll.Add(source);
            }
        }

        /// <summary>
        /// Resumes what PauseAll paused (when the window gets focus back).
        /// </summary>
        public void ResumeAll()
        {
            if (!Available)
                return;

            foreach (int source in _pausedByPauseAll)
                AL.SourcePlay(source);
            _pausedByPauseAll.Clear();
        }

        /// <summary>
        /// Frees the sources, the buffers, and OpenAL itself.
        /// </summary>
        public void Delete()
        {
            if (!Available)
                return;

            foreach (int source in AllSources())
                AL.SourceStop(source);
            AL.DeleteSources(_oneShotSources);
            foreach (int source in _loopSources.Values)
                AL.DeleteSource(source);
            foreach (List<int> variants in _buffers.Values)
            {
                foreach (int buffer in variants)
                    AL.DeleteBuffer(buffer);
            }

            ALC.MakeContextCurrent(ALContext.Null);
            ALC.DestroyContext(_context);
            ALC.CloseDevice(_device);
        }
        #endregion

        #region Helper Methods
        /// <summary>
        /// Loads every file in the table into a buffer, and gives each looping sound its own source.
        /// </summary>
        /// <returns>The total size of the loaded samples, in bytes.</returns>
        private int LoadSounds()
        {
            int totalBytes = 0;

            foreach (var (sound, settings) in SoundTable)
            {
                var variants = new List<int>();
                foreach (string file in settings.Files)
                {
                    var (loaded, data, format, sampleRate) = WavLoader.Load(file);
                    if (!loaded)
                        continue;

                    int buffer = AL.GenBuffer();
                    AL.BufferData(buffer, format, data, sampleRate);
                    variants.Add(buffer);
                    totalBytes += data.Length;
                }

                // A sound whose files all failed is left out, so playing it does nothing
                if (variants.Count == 0)
                    continue;
                _buffers[sound] = variants;

                if (settings.Looping)
                {
                    int source = AL.GenSource();
                    AL.Source(source, ALSourcei.Buffer, variants[0]);
                    AL.Source(source, ALSourceb.Looping, true);
                    SetGain(source, settings.Volume);
                    _loopSources[sound] = source;
                }
            }

            return totalBytes;
        }

        /// <summary>
        /// The pool index of a source that isn't playing, or if they're all busy, the one that started longest ago.
        /// </summary>
        private int FindFreeSource()
        {
            int oldest = 0;
            for (int i = 0; i < _oneShotSources.Length; i++)
            {
                ALSourceState state = GetState(_oneShotSources[i]);
                if (state != ALSourceState.Playing && state != ALSourceState.Paused)
                    return i;

                if (_startedAt[i] < _startedAt[oldest])
                    oldest = i;
            }
            return oldest;
        }

        /// <summary>
        /// A looping sound's source, if audio is working and the sound loaded.
        /// </summary>
        private bool TryGetLoopSource(Sound sound, out int source)
        {
            source = 0;
            return Available && _loopSources.TryGetValue(sound, out source);
        }
        
        /// <summary>
        /// Sets a source's volume, remembering it so muting and unmuting can put it back.
        /// </summary>
        private void SetGain(int source, float gain)
        {
            _gains[source] = gain;
            ApplyGain(source);
        }

        /// <summary>
        /// Sends a source's volume to OpenAL: its own volume, or silence while muted.
        /// </summary>
        private void ApplyGain(int source)
        {
            if (!_gains.TryGetValue(source, out float gain))
                return;

            float master = _muted ? MUTEDVOLUME : MASTERVOLUME;
            AL.Source(source, ALSourcef.Gain, gain * master);
        }

        /// <summary>
        /// Every source: the looping ones, then the pool.
        /// </summary>
        private IEnumerable<int> AllSources() => _loopSources.Values.Concat(_oneShotSources);

        /// <summary>
        /// Whether a source is playing, paused, or stopped.
        /// </summary>
        private static ALSourceState GetState(int source) =>
            (ALSourceState)AL.GetSource(source, ALGetSourcei.SourceState);

        /// <summary>
        /// Logs any OpenAL error, with where it happened.
        /// </summary>
        private static void CheckALError(string context)
        {
            ALError error = AL.GetError();
            if (error != ALError.NoError)
                Log.Error($"OpenAL error in {context}: {AL.GetErrorString(error)}");
        }
        #endregion
    }
}
