using System;
using UnityEngine;

namespace VRTargetRush
{
    /// <summary>
    /// The single rhythm clock for Beat Rush. Music is started with <see cref="AudioSource.PlayScheduled"/> on the DSP
    /// clock, and every beat-related question (song time, current beat, nearest beat, beat events) is answered here from
    /// <see cref="AudioSettings.dspTime"/>, never from accumulated frame timers. Targets and weapons only read from it.
    /// Beat n happens at song time: offset + n * (60 / BPM).
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public class BeatManager : MonoBehaviour
    {
        public static BeatManager Instance { get; private set; }

        [SerializeField] AudioSource musicSource;
        [Tooltip("Optional metronome click, scheduled sample-accurately on each beat (used while previewing).")]
        [SerializeField] AudioClip clickClip;
        [SerializeField, Range(0f, 1f)] float clickVolume = 0.5f;

        public float Bpm { get; private set; } = 120f;
        /// <summary>Song time (seconds) of beat 0.</summary>
        public double Offset { get; private set; }
        public double BeatInterval => 60.0 / Bpm;
        public AudioClip Clip => musicSource != null ? musicSource.clip : null;
        /// <summary>True from the moment a song is scheduled until it is stopped or ends.</summary>
        public bool IsRunning { get; private set; }
        public bool IsPreview { get; private set; }
        public bool MetronomeEnabled { get; set; }
        /// <summary>Index of the last beat event raised (-1 before the first beat).</summary>
        public int CurrentBeat { get; private set; } = -1;

        // ---- diagnostics (debug overlay)
        /// <summary>Song time at which the last beat event was actually raised.</summary>
        public double LastBeatEventTime { get; private set; }
        /// <summary>Actual minus scheduled time of the last beat event (seconds). Should be a few ms at most.</summary>
        public double LastBeatJitter { get; private set; }
        public double NextBeatTime => BeatTime(CurrentBeat + 1);
        /// <summary>Playback position reported by the AudioSource itself (samples / frequency).</summary>
        public double MusicSourceTime =>
            musicSource != null && musicSource.clip != null && musicSource.isPlaying
                ? (double)musicSource.timeSamples / musicSource.clip.frequency : 0.0;
        public const int BeatLogSize = 6;
        readonly int[] beatLogIndex = new int[BeatLogSize];
        readonly double[] beatLogActual = new double[BeatLogSize];
        int beatLogCount;
        int beatLogHead;

        /// <summary>Recent beat events, newest first: i = 0..BeatLogCount-1.</summary>
        public int BeatLogCount => beatLogCount;
        public void GetBeatLog(int i, out int beat, out double actual, out double expected)
        {
            int idx = ((beatLogHead - 1 - i) % BeatLogSize + BeatLogSize) % BeatLogSize;
            beat = beatLogIndex[idx];
            actual = beatLogActual[idx];
            expected = BeatTime(beat);
        }

        /// <summary>Raised on every beat with the beat index (0, 1, 2, ...).</summary>
        public event Action<int> OnBeat;
        public event Action OnSongStarted;
        public event Action OnSongEnded;

        double songStartDsp;
        double stopAtSongTime;
        bool startedRaised;
        double lastDsp = -1;
        double lastDspRealtime;
        double lastReturned;
        double pauseDsp = -1;
        int nextClickBeat;
        AudioSource[] clickSources;
        int clickIndex;

        void Awake()
        {
            Instance = this;
            if (musicSource == null)
            {
                musicSource = gameObject.AddComponent<AudioSource>();
            }
            musicSource.playOnAwake = false;
            musicSource.loop = false;
            musicSource.spatialBlend = 0f;
            musicSource.priority = 0;

            if (clickClip == null) clickClip = CreateClick();

            clickSources = new AudioSource[2];
            for (int i = 0; i < clickSources.Length; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.volume = clickVolume;
                clickSources[i] = s;
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetTiming(float bpm, double offsetSeconds)
        {
            Bpm = Mathf.Clamp(bpm, 30f, 300f);
            Offset = offsetSeconds;
            if (IsRunning) ResyncBeatCounter();
        }

        public void SetClickClip(AudioClip clip) => clickClip = clip;

        /// <summary>
        /// Schedules the song to start <paramref name="startDelay"/> seconds from now on the DSP clock.
        /// <paramref name="maxDuration"/> stops the song early (0 = play to the end).
        /// </summary>
        public void Play(AudioClip clip, float bpm, double offsetSeconds, double startDelay, double maxDuration, bool preview)
        {
            Stop(false);
            if (clip == null) return;
            musicSource.clip = clip;
            SetTiming(bpm, offsetSeconds);
            IsPreview = preview;

            songStartDsp = AudioSettings.dspTime + Math.Max(0.05, startDelay);
            musicSource.PlayScheduled(songStartDsp);
            stopAtSongTime = maxDuration > 0 ? Math.Min(maxDuration, clip.length) : clip.length;

            lastDsp = -1;
            lastReturned = double.MinValue;
            startedRaised = false;
            beatLogCount = 0;
            beatLogHead = 0;
            LastBeatJitter = 0;
            IsRunning = true;
            ResyncBeatCounter();
        }

        public void Stop() => Stop(true);

        void Stop(bool raiseEnded)
        {
            bool was = IsRunning;
            IsRunning = false;
            if (musicSource != null) musicSource.Stop();
            if (clickSources != null)
                foreach (var s in clickSources) s.Stop();
            CurrentBeat = -1;
            if (was && raiseEnded) OnSongEnded?.Invoke();
        }

        /// <summary>Current DSP time, smoothed between audio buffer updates and never going backwards.</summary>
        public double DspNow
        {
            get
            {
                double dsp = AudioSettings.dspTime;
                double real = Time.realtimeSinceStartupAsDouble;
                if (dsp != lastDsp)
                {
                    lastDsp = dsp;
                    lastDspRealtime = real;
                }
                // dspTime advances in buffer-sized steps; interpolate with the real-time clock (capped to one step).
                double t = dsp + Math.Min(real - lastDspRealtime, 0.05);
                if (t < lastReturned) t = lastReturned;
                lastReturned = t;
                return t;
            }
        }

        /// <summary>Seconds since the song started (negative while waiting for a scheduled start).</summary>
        public double SongTime => IsRunning ? DspNow - songStartDsp : 0.0;

        /// <summary>Song time at which the session should end (song end or the configured duration).</summary>
        public double PlayLength => stopAtSongTime;

        public double BeatTime(int beat) => Offset + beat * BeatInterval;

        /// <summary>Signed difference (seconds) between a song time and the closest beat. Negative = early.</summary>
        public double OffsetFromNearestBeat(double songTime)
        {
            double n = Math.Round((songTime - Offset) / BeatInterval);
            return songTime - (Offset + n * BeatInterval);
        }

        /// <summary>0 at a beat, rising to 1 just before the next beat.</summary>
        public float BeatPhase
        {
            get
            {
                if (!IsRunning) return 0f;
                double x = (SongTime - Offset) / BeatInterval;
                return (float)(x - Math.Floor(x));
            }
        }

        void ResyncBeatCounter()
        {
            double t = Math.Max(0.0, SongTime);
            // Last beat strictly before "now": the next event will be the first beat at or after the current time.
            int beat = (int)Math.Ceiling((t - Offset) / BeatInterval) - 1;
            CurrentBeat = beat;
            nextClickBeat = beat + 1;
        }

        void Update()
        {
            if (!IsRunning) return;

            double songTime = SongTime;
            if (songTime < 0) return;

            if (!startedRaised)
            {
                startedRaised = true;
                OnSongStarted?.Invoke();
            }

            int beat = (int)Math.Floor((songTime - Offset) / BeatInterval);
            while (CurrentBeat < beat)
            {
                CurrentBeat++;
                if (CurrentBeat < 0) continue;
                LastBeatEventTime = songTime;
                LastBeatJitter = songTime - BeatTime(CurrentBeat);
                beatLogIndex[beatLogHead] = CurrentBeat;
                beatLogActual[beatLogHead] = songTime;
                beatLogHead = (beatLogHead + 1) % BeatLogSize;
                if (beatLogCount < BeatLogSize) beatLogCount++;
                OnBeat?.Invoke(CurrentBeat);
            }

            if (MetronomeEnabled && clickClip != null) ScheduleClicks(songTime);

            if (songTime >= stopAtSongTime) Stop(true);
        }

        void ScheduleClicks(double songTime)
        {
            // Schedule the next click ~100 ms ahead so it lands exactly on the beat (DSP accurate).
            while (true)
            {
                if (nextClickBeat < 0) nextClickBeat = 0;
                double beatSongTime = BeatTime(nextClickBeat);
                if (beatSongTime - songTime > 0.1) break;
                if (beatSongTime >= songTime - 0.01)
                {
                    var src = clickSources[clickIndex];
                    clickIndex = (clickIndex + 1) % clickSources.Length;
                    src.clip = clickClip;
                    src.volume = clickVolume * (nextClickBeat % 4 == 0 ? 1f : 0.6f);
                    src.pitch = nextClickBeat % 4 == 0 ? 1.5f : 1f;
                    src.PlayScheduled(songStartDsp + beatSongTime);
                }
                nextClickBeat++;
            }
        }

        static AudioClip CreateClick()
        {
            const int rate = 44100;
            int n = rate / 30; // ~33 ms
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                data[i] = Mathf.Sin(2f * Mathf.PI * 1600f * t) * Mathf.Exp(-t * 120f) * 0.8f;
            }
            var clip = AudioClip.Create("Metronome Click", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void OnApplicationPause(bool paused)
        {
            if (!IsRunning) return;
            if (paused)
            {
                pauseDsp = AudioSettings.dspTime;
                musicSource.Pause();
            }
            else if (pauseDsp >= 0)
            {
                // Shift the song start by however long the DSP clock ran while paused, then resume.
                songStartDsp += AudioSettings.dspTime - pauseDsp;
                pauseDsp = -1;
                musicSource.UnPause();
            }
        }
    }
}
