using UnityEngine;

namespace VRTargetRush
{
    public enum Sfx { Shoot, Hit, BonusHit, PenaltyHit, Miss, DryFire, Reload, ReloadDone, CountdownBeep, Go, GameOver, Combo, Expire, UIClick }

    /// <summary>
    /// Plays game sound effects through a small pool of AudioSources (no per-shot allocations).
    /// Any clip left empty in the Inspector is synthesised procedurally at startup, so the game has sound
    /// out of the box; drop real clips into the slots to replace them.
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        [SerializeField, Range(0f, 1f)] float masterVolume = 0.8f;
        [SerializeField] int voiceCount = 12;

        [Header("Optional clip overrides (leave empty to use generated sounds)")]
        [SerializeField] AudioClip shoot;
        [SerializeField] AudioClip hit;
        [SerializeField] AudioClip bonusHit;
        [SerializeField] AudioClip penaltyHit;
        [SerializeField] AudioClip miss;
        [SerializeField] AudioClip dryFire;
        [SerializeField] AudioClip reload;
        [SerializeField] AudioClip reloadDone;
        [SerializeField] AudioClip countdownBeep;
        [SerializeField] AudioClip go;
        [SerializeField] AudioClip gameOver;
        [SerializeField] AudioClip combo;
        [SerializeField] AudioClip expire;
        [SerializeField] AudioClip uiClick;

        const int SampleRate = 44100;
        AudioClip[] clips;
        AudioSource[] voices;
        AudioSource uiVoice;
        int nextVoice;

        void Awake()
        {
            BuildClips();
            voices = new AudioSource[Mathf.Max(1, voiceCount)];
            for (int i = 0; i < voices.Length; i++)
            {
                var go = new GameObject("Voice " + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0.85f; // mostly 3D so shots/hits are localised, but always audible
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 2f;
                src.maxDistance = 40f;
                src.dopplerLevel = 0f;
                voices[i] = src;
            }
            uiVoice = gameObject.AddComponent<AudioSource>();
            uiVoice.playOnAwake = false;
            uiVoice.spatialBlend = 0f;
        }

        public void Play(Sfx sfx, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            var clip = clips[(int)sfx];
            if (clip == null) return;
            var src = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            src.transform.position = position;
            src.pitch = pitch;
            src.clip = clip;
            src.volume = volume * masterVolume;
            src.Play();
        }

        public void Play2D(Sfx sfx, float volume = 1f)
        {
            var clip = clips[(int)sfx];
            if (clip != null) uiVoice.PlayOneShot(clip, volume * masterVolume);
        }

        public void PlayTargetHit(Target target, Vector3 position)
        {
            switch (target.Type)
            {
                case TargetType.Bonus: Play(Sfx.BonusHit, position); break;
                case TargetType.Penalty: Play(Sfx.PenaltyHit, position); break;
                case TargetType.Precision: Play(Sfx.Hit, position, 1f, 1.25f); break;
                default: Play(Sfx.Hit, position); break;
            }
        }

        // ---------------------------------------------------------------- procedural sounds

        enum Wave { Sine, Square, Saw, Noise }

        void BuildClips()
        {
            clips = new AudioClip[System.Enum.GetValues(typeof(Sfx)).Length];
            clips[(int)Sfx.Shoot] = shoot != null ? shoot : Tone("Shoot", 0.14f, 1400f, 180f, Wave.Saw, 0.35f, 0.25f);
            clips[(int)Sfx.Hit] = hit != null ? hit : Seq("Hit", 0.07f, 0.4f, Wave.Sine, 880f, 1320f);
            clips[(int)Sfx.BonusHit] = bonusHit != null ? bonusHit : Seq("BonusHit", 0.07f, 0.4f, Wave.Square, 784f, 988f, 1175f, 1568f);
            clips[(int)Sfx.PenaltyHit] = penaltyHit != null ? penaltyHit : Tone("PenaltyHit", 0.4f, 160f, 110f, Wave.Square, 0.35f, 0f);
            clips[(int)Sfx.Miss] = miss != null ? miss : Tone("Miss", 0.06f, 300f, 120f, Wave.Noise, 0.15f, 1f);
            clips[(int)Sfx.DryFire] = dryFire != null ? dryFire : Tone("DryFire", 0.035f, 2000f, 2000f, Wave.Noise, 0.3f, 1f);
            clips[(int)Sfx.Reload] = reload != null ? reload : Tone("Reload", 0.35f, 220f, 660f, Wave.Saw, 0.25f, 0.35f);
            clips[(int)Sfx.ReloadDone] = reloadDone != null ? reloadDone : Seq("ReloadDone", 0.05f, 0.3f, Wave.Square, 1046f, 1568f);
            clips[(int)Sfx.CountdownBeep] = countdownBeep != null ? countdownBeep : Tone("Beep", 0.15f, 880f, 880f, Wave.Sine, 0.4f, 0f);
            clips[(int)Sfx.Go] = go != null ? go : Tone("Go", 0.45f, 1320f, 1320f, Wave.Square, 0.3f, 0f);
            clips[(int)Sfx.GameOver] = gameOver != null ? gameOver : Seq("GameOver", 0.22f, 0.35f, Wave.Square, 784f, 659f, 523f, 392f);
            clips[(int)Sfx.Combo] = combo != null ? combo : Tone("Combo", 0.3f, 600f, 1800f, Wave.Square, 0.25f, 0f);
            clips[(int)Sfx.Expire] = expire != null ? expire : Tone("Expire", 0.12f, 420f, 260f, Wave.Sine, 0.2f, 0f);
            clips[(int)Sfx.UIClick] = uiClick != null ? uiClick : Tone("Click", 0.04f, 1500f, 1200f, Wave.Sine, 0.35f, 0f);
        }

        static AudioClip Tone(string name, float duration, float f0, float f1, Wave wave, float volume, float noiseMix)
        {
            int n = Mathf.CeilToInt(duration * SampleRate);
            var data = new float[n];
            var rng = new System.Random(name.GetHashCode());
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                float f = Mathf.Lerp(f0, f1, t);
                phase += f / SampleRate;
                float s = Sample(wave, phase, rng);
                if (noiseMix > 0f) s = Mathf.Lerp(s, (float)(rng.NextDouble() * 2 - 1), noiseMix);
                data[i] = s * Envelope(t) * volume;
            }
            var clip = AudioClip.Create(name, n, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip Seq(string name, float noteDuration, float volume, Wave wave, params float[] notes)
        {
            int per = Mathf.CeilToInt(noteDuration * SampleRate);
            var data = new float[per * notes.Length];
            var rng = new System.Random(name.GetHashCode());
            for (int k = 0; k < notes.Length; k++)
            {
                double phase = 0;
                for (int i = 0; i < per; i++)
                {
                    phase += notes[k] / SampleRate;
                    data[k * per + i] = Sample(wave, phase, rng) * Envelope((float)i / per) * volume;
                }
            }
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static float Sample(Wave wave, double phase, System.Random rng)
        {
            double p = phase - System.Math.Floor(phase);
            switch (wave)
            {
                case Wave.Square: return p < 0.5 ? 0.6f : -0.6f;
                case Wave.Saw: return (float)(p * 2.0 - 1.0) * 0.7f;
                case Wave.Noise: return (float)(rng.NextDouble() * 2 - 1);
                default: return Mathf.Sin((float)(p * Mathf.PI * 2.0));
            }
        }

        // Fast attack, smooth decay; avoids clicks at clip boundaries.
        static float Envelope(float t)
        {
            float attack = Mathf.Clamp01(t / 0.03f);
            float release = 1f - t;
            return attack * release * release;
        }
    }
}
