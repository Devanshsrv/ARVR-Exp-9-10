using UnityEngine;
using UnityEngine.UI;

namespace VRTargetRush
{
    /// <summary>
    /// Simple beat indicator driven only by <see cref="BeatManager.OnBeat"/>: a 4-dot bar on the HUD (beat within the
    /// bar lights up and pulses), a dot on the Song Setup screen while previewing, and a gentle emission pulse on the
    /// arena's beat strips. The pulse is a soft brightness bump that decays in ~0.2 s - no full-screen flashing.
    /// </summary>
    public class BeatVisualizer : MonoBehaviour
    {
        [SerializeField] BeatManager beatManager;
        [SerializeField] GameManager gameManager;

        [Header("HUD beat bar (shown during Beat Rush rounds)")]
        [SerializeField] GameObject hudBeatBar;
        [SerializeField] Image[] beatDots;

        [Header("Setup screen")]
        [SerializeField] Image previewDot;

        [Header("Arena")]
        [SerializeField] Renderer[] arenaPulseRenderers;
        [SerializeField] float arenaPulseStrength = 1.4f;

        static readonly Color DotIdle = new Color(1f, 1f, 1f, 0.15f);
        static readonly Color DotOn = new Color(1f, 0.3f, 0.8f, 1f);
        static readonly Color DotDownbeat = new Color(0.3f, 1f, 1f, 1f);
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        Material arenaMaterial;
        Color arenaBaseEmission;
        float pulse;
        int activeDot = -1;

        void Awake()
        {
            if (arenaPulseRenderers != null && arenaPulseRenderers.Length > 0 && arenaPulseRenderers[0] != null)
            {
                // One runtime material instance shared by all strips, so the material asset is never modified.
                arenaMaterial = new Material(arenaPulseRenderers[0].sharedMaterial);
                arenaBaseEmission = arenaMaterial.GetColor(EmissionId);
                foreach (var r in arenaPulseRenderers)
                    if (r != null) r.sharedMaterial = arenaMaterial;
            }
            if (hudBeatBar != null) hudBeatBar.SetActive(false);
            ResetDots();
        }

        void OnDestroy()
        {
            if (arenaMaterial != null) Destroy(arenaMaterial);
        }

        void OnEnable()
        {
            if (beatManager != null)
            {
                beatManager.OnBeat += HandleBeat;
                beatManager.OnSongEnded += HandleSongEnded;
            }
            if (gameManager != null) gameManager.StateChanged += HandleState;
        }

        void OnDisable()
        {
            if (beatManager != null)
            {
                beatManager.OnBeat -= HandleBeat;
                beatManager.OnSongEnded -= HandleSongEnded;
            }
            if (gameManager != null) gameManager.StateChanged -= HandleState;
        }

        void HandleState(GameState state)
        {
            bool show = gameManager.IsBeatRush && (state == GameState.Countdown || state == GameState.Playing);
            if (hudBeatBar != null) hudBeatBar.SetActive(show);
            if (!show) ResetDots();
        }

        void HandleBeat(int beat)
        {
            pulse = 1f;
            int dot = beat % 4;
            if (beatDots != null && beatDots.Length > 0)
            {
                if (activeDot >= 0 && activeDot < beatDots.Length && beatDots[activeDot] != null)
                {
                    beatDots[activeDot].color = DotIdle;
                    beatDots[activeDot].rectTransform.localScale = Vector3.one;
                }
                activeDot = dot % beatDots.Length;
                if (beatDots[activeDot] != null) beatDots[activeDot].color = dot == 0 ? DotDownbeat : DotOn;
            }
        }

        void HandleSongEnded()
        {
            pulse = 0f;
            ResetDots();
            Apply();
        }

        void ResetDots()
        {
            activeDot = -1;
            if (beatDots != null)
                foreach (var d in beatDots)
                    if (d != null) { d.color = DotIdle; d.rectTransform.localScale = Vector3.one; }
            if (previewDot != null) previewDot.color = DotIdle;
        }

        void Update()
        {
            if (pulse <= 0f) return;
            pulse = Mathf.Max(0f, pulse - Time.deltaTime * 5f);
            Apply();
        }

        void Apply()
        {
            float p = pulse * pulse; // ease-out
            if (activeDot >= 0 && beatDots != null && activeDot < beatDots.Length && beatDots[activeDot] != null)
                beatDots[activeDot].rectTransform.localScale = Vector3.one * (1f + 0.45f * p);
            if (previewDot != null)
            {
                Color c = Color.Lerp(DotIdle, DotOn, p);
                previewDot.color = c;
                previewDot.rectTransform.localScale = Vector3.one * (1f + 0.4f * p);
            }
            if (arenaMaterial != null) arenaMaterial.SetColor(EmissionId, arenaBaseEmission * (1f + arenaPulseStrength * p));
        }
    }
}
