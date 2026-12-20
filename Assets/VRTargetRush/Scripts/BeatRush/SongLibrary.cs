using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace VRTargetRush
{
    /// <summary>One selectable song: a file in the songs folder, or the built-in generated demo track.</summary>
    public class SongEntry
    {
        public string DisplayName;
        public string FilePath;      // null for the built-in demo
        public AudioType AudioType;
        public bool IsDemo;          // built-in generated track (no file)
        public bool IsBeatTest;      // the built-in 120 BPM click track
        public float SuggestedBpm;   // 0 = unknown
    }

    /// <summary>
    /// Finds songs in <c>Application.persistentDataPath/BeatRushSongs</c> (created automatically) and loads the selected
    /// one at runtime with UnityWebRequestMultimedia. OGG, MP3 and WAV are supported on Quest/Android and desktop.
    /// Only one song clip is kept in memory at a time. A procedurally generated "Demo Beat" (128 BPM, beat 0 at 0 s)
    /// is always available so the mode works before any music has been copied to the device.
    /// </summary>
    public class SongLibrary : MonoBehaviour
    {
        public const string FolderName = "BeatRushSongs";
        public const float DemoBpm = 128f;
        public const float TestBpm = 120f;
        const float DemoSeconds = 128f; // 68 bars at 128 BPM

        static readonly Regex BpmInName = new Regex(@"(\d{2,3})\s*bpm", RegexOptions.IgnoreCase);

        readonly List<SongEntry> songs = new List<SongEntry>();
        AudioClip loadedClip;
        SongEntry loadedEntry;
        AudioClip demoClip;
        AudioClip testClip;
        Coroutine loadRoutine;

        public IReadOnlyList<SongEntry> Songs => songs;
        public string SongsFolder => Path.Combine(Application.persistentDataPath, FolderName);
        public bool IsLoading { get; private set; }
        public string LastError { get; private set; }

        public static readonly string SupportedFormatsLabel = "OGG, MP3 or WAV";

        void Awake()
        {
            Refresh();
        }

        /// <summary>Creates the songs folder if needed and rescans it.</summary>
        public void Refresh()
        {
            songs.Clear();
            songs.Add(new SongEntry { DisplayName = "BEAT TEST (built-in click track, 120 BPM)", IsDemo = true, IsBeatTest = true, SuggestedBpm = TestBpm });
            songs.Add(new SongEntry { DisplayName = "DEMO BEAT (built-in, 128 BPM)", IsDemo = true, SuggestedBpm = DemoBpm });
            LastError = null;
            try
            {
                Directory.CreateDirectory(SongsFolder);
                var files = Directory.GetFiles(SongsFolder);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    var type = AudioTypeFor(f);
                    if (type == AudioType.UNKNOWN) continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    var m = BpmInName.Match(name);
                    songs.Add(new SongEntry
                    {
                        DisplayName = name,
                        FilePath = f,
                        AudioType = type,
                        SuggestedBpm = m.Success ? float.Parse(m.Groups[1].Value) : 0f,
                    });
                }
            }
            catch (Exception e)
            {
                LastError = "Could not read songs folder: " + e.Message;
                Debug.LogWarning("[BeatRush] " + LastError);
            }
        }

        public static AudioType AudioTypeFor(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".ogg": return AudioType.OGGVORBIS;
                case ".mp3": return AudioType.MPEG;
                case ".wav": return AudioType.WAV;
                default: return AudioType.UNKNOWN;
            }
        }

        /// <summary>Loads a song (asynchronously for files) and calls back with the clip, or null on failure.</summary>
        public void Load(SongEntry entry, Action<AudioClip> onDone)
        {
            if (entry == null) { onDone?.Invoke(null); return; }
            if (loadRoutine != null) { StopCoroutine(loadRoutine); loadRoutine = null; IsLoading = false; }

            if (entry == loadedEntry && loadedClip != null) { onDone?.Invoke(loadedClip); return; }

            if (entry.IsBeatTest)
            {
                if (testClip == null) testClip = CreateBeatTestClip();
                SetLoaded(entry, testClip);
                onDone?.Invoke(testClip);
                return;
            }
            if (entry.IsDemo)
            {
                if (demoClip == null) demoClip = CreateDemoClip();
                SetLoaded(entry, demoClip);
                onDone?.Invoke(demoClip);
                return;
            }
            loadRoutine = StartCoroutine(LoadFile(entry, onDone));
        }

        IEnumerator LoadFile(SongEntry entry, Action<AudioClip> onDone)
        {
            IsLoading = true;
            LastError = null;
            string uri = new Uri(entry.FilePath).AbsoluteUri; // file:///... with proper escaping
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, entry.AudioType))
            {
                var handler = (DownloadHandlerAudioClip)req.downloadHandler;
                handler.streamAudio = false;   // fully loaded so PlayScheduled timing is exact
                handler.compressed = false;    // decode once; no per-frame decode cost during play
                yield return req.SendWebRequest();

                AudioClip clip = null;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    clip = handler.audioClip;
                    if (clip == null || clip.length <= 0.5f)
                    {
                        LastError = "Unsupported or empty audio file.";
                        clip = null;
                    }
                }
                else LastError = "Load failed: " + req.error;

                IsLoading = false;
                loadRoutine = null;
                if (clip != null)
                {
                    clip.name = entry.DisplayName;
                    SetLoaded(entry, clip);
                }
                else Debug.LogWarning("[BeatRush] " + LastError + " (" + entry.FilePath + ")");
                onDone?.Invoke(clip);
            }
        }

        void SetLoaded(SongEntry entry, AudioClip clip)
        {
            // Free the previous file clip (never the cached demo clip).
            if (loadedClip != null && loadedClip != clip && loadedClip != demoClip && loadedClip != testClip) Destroy(loadedClip);
            loadedClip = clip;
            loadedEntry = entry;
        }

        // ------------------------------------------------------------------ saved per-song timing

        static string Key(SongEntry e, string what) =>
            "BeatRush." + what + "." + (e.IsBeatTest ? "__beattest__" : e.IsDemo ? "__demo__" : e.DisplayName);

        public static float GetSavedBpm(SongEntry e)
        {
            float fallback = e.SuggestedBpm > 0 ? e.SuggestedBpm : 120f;
            return PlayerPrefs.GetFloat(Key(e, "Bpm"), fallback);
        }

        public static int GetSavedOffsetMs(SongEntry e) => PlayerPrefs.GetInt(Key(e, "OffsetMs"), 0);

        public static void SaveTiming(SongEntry e, float bpm, int offsetMs)
        {
            PlayerPrefs.SetFloat(Key(e, "Bpm"), bpm);
            PlayerPrefs.SetInt(Key(e, "OffsetMs"), offsetMs);
            PlayerPrefs.Save();
        }

        // ------------------------------------------------------------------ built-in beat test track

        /// <summary>
        /// Exactly 120 BPM click track, beat 0 at 0.000 s: a high click on every downbeat, a lower click on the other
        /// beats, and a quiet hum so you can tell the track is playing. Use it with offset 0 to verify sync.
        /// </summary>
        public static AudioClip CreateBeatTestClip()
        {
            const int rate = 44100;
            const float seconds = 64f;
            int total = Mathf.CeilToInt(seconds * rate);
            var data = new float[total];
            int samplesPerBeat = rate / 2; // 120 BPM = 0.5 s, an exact number of samples
            for (int i = 0; i < total; i++)
                data[i] = 0.04f * Mathf.Sin(2f * Mathf.PI * 110f * i / rate);
            int clickLen = (int)(0.05f * rate);
            for (int b = 0; b * samplesPerBeat < total; b++)
            {
                int start = b * samplesPerBeat;
                float freq = b % 4 == 0 ? 1760f : 880f;
                float amp = b % 4 == 0 ? 0.9f : 0.6f;
                for (int i = 0; i < clickLen && start + i < total; i++)
                {
                    float t = (float)i / rate;
                    data[start + i] += Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 70f) * amp;
                }
            }
            var clip = AudioClip.Create("Beat Test 120 BPM", total, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ------------------------------------------------------------------ built-in demo track

        /// <summary>Synthesises a simple 128 BPM electro loop (kick, clap, hats, bass) with beat 0 at exactly 0 s.</summary>
        public static AudioClip CreateDemoClip()
        {
            const int rate = 44100;
            int total = Mathf.CeilToInt(DemoSeconds * rate);
            var data = new float[total];
            double beat = 60.0 / DemoBpm;
            int samplesPerBeat = (int)Math.Round(beat * rate);
            var rng = new System.Random(1234);
            float[] bassNotes = { 55f, 55f, 65.41f, 49f }; // A1 A1 C2 G1, one per bar
            float[] arp = { 440f, 523.25f, 659.25f, 523.25f };

            int beats = total / samplesPerBeat;
            for (int b = 0; b < beats; b++)
            {
                int start = b * samplesPerBeat;
                int bar = b / 4;
                bool intro = bar < 2;
                bool breakdown = bar % 16 >= 14;

                // Kick on every beat
                if (!breakdown)
                    for (int i = 0; i < Mathf.Min(samplesPerBeat, (int)(0.25 * rate)); i++)
                    {
                        double t = (double)i / rate;
                        double f = 45 + 110 * Math.Exp(-t * 30);
                        double env = Math.Exp(-t * 14);
                        data[start + i] += (float)(Math.Sin(2 * Math.PI * f * t) * env * 0.85);
                    }

                // Clap on beats 2 and 4
                if (!intro && (b % 4 == 1 || b % 4 == 3))
                    for (int i = 0; i < (int)(0.12 * rate); i++)
                    {
                        double t = (double)i / rate;
                        data[start + i] += (float)((rng.NextDouble() * 2 - 1) * Math.Exp(-t * 28) * 0.35);
                    }

                // Hi-hats on the off-beat 8ths
                if (!intro)
                {
                    int hat = start + samplesPerBeat / 2;
                    double prev = 0;
                    for (int i = 0; i < (int)(0.04 * rate) && hat + i < total; i++)
                    {
                        double n = rng.NextDouble() * 2 - 1;
                        double hp = n - prev; prev = n; // crude high-pass
                        data[hat + i] += (float)(hp * Math.Exp(-i / (double)rate * 90) * 0.12);
                    }
                }

                // Bass on the off-beats
                if (bar >= 4 && !breakdown)
                {
                    int bs = start + samplesPerBeat / 2;
                    float f = bassNotes[bar % 4];
                    for (int i = 0; i < samplesPerBeat / 2 - 200 && bs + i < total; i++)
                    {
                        double t = (double)i / rate;
                        double saw = 2 * ((f * t) % 1.0) - 1;
                        double env = Math.Min(1, t * 200) * Math.Exp(-t * 6);
                        data[bs + i] += (float)(saw * env * 0.22);
                    }
                }

                // Arpeggio (16ths) in the second half of each 16-bar phrase
                if (bar >= 8 && bar % 16 >= 8 && !breakdown)
                    for (int s = 0; s < 4; s++)
                    {
                        int ns = start + s * samplesPerBeat / 4;
                        float f = arp[(b * 4 + s) % arp.Length] * (bar % 4 == 2 ? 1.189f : 1f);
                        for (int i = 0; i < samplesPerBeat / 4 && ns + i < total; i++)
                        {
                            double t = (double)i / rate;
                            double sq = Math.Sin(2 * Math.PI * f * t) > 0 ? 1 : -1;
                            data[ns + i] += (float)(sq * Math.Exp(-t * 18) * 0.06);
                        }
                    }
            }

            // Soft clip + fade out
            for (int i = 0; i < total; i++)
            {
                float x = data[i];
                x = x / (1f + Mathf.Abs(x));
                float fade = Mathf.Clamp01((total - i) / (float)(rate * 2));
                data[i] = x * 0.9f * fade;
            }

            var clip = AudioClip.Create("Demo Beat", total, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
