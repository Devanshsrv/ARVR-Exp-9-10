using TMPro;
using UnityEngine;

namespace VRTargetRush
{
    /// <summary>
    /// Lightweight visual feedback: one shared world-space particle system (emitted with EmitParams, no
    /// instantiation) for hit bursts / impact sparks, plus a pool of floating score popups.
    /// </summary>
    public class EffectsManager : MonoBehaviour
    {
        [SerializeField] ParticleSystem burstParticles;
        [SerializeField] TextMeshPro popupTemplate;
        [SerializeField] int popupPoolSize = 10;
        [SerializeField] float popupDuration = 0.9f;
        [SerializeField] float popupRise = 0.7f;
        [SerializeField] Transform viewer;

        static readonly Color PositiveColor = new Color(0.4f, 1f, 0.6f);
        static readonly Color NegativeColor = new Color(1f, 0.3f, 0.3f);
        static readonly Color SparkColor = new Color(1f, 0.85f, 0.5f);

        TextMeshPro[] popups;
        float[] popupStart;
        Vector3[] popupOrigin;
        Color[] popupColor;
        int nextPopup;
        int activePopups;

        void Awake()
        {
            if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
            if (popupTemplate != null)
            {
                popupTemplate.gameObject.SetActive(false);
                popups = new TextMeshPro[popupPoolSize];
                popupStart = new float[popupPoolSize];
                popupOrigin = new Vector3[popupPoolSize];
                popupColor = new Color[popupPoolSize];
                for (int i = 0; i < popupPoolSize; i++)
                {
                    popups[i] = Instantiate(popupTemplate, transform);
                    popups[i].gameObject.SetActive(false);
                    popupStart[i] = -1f;
                }
            }
        }

        public void PlayTargetHit(Target target, Vector3 point, int points, int comboBonus)
        {
            int count = target.Type == TargetType.Bonus ? 40 : target.Type == TargetType.Penalty ? 30 : 22;
            Emit(target.transform.position, target.EffectColor, count, target.Type == TargetType.Bonus ? 6f : 4f);

            Color c = points >= 0 ? PositiveColor : NegativeColor;
            if (target.Type == TargetType.Bonus) c = new Color(1f, 0.85f, 0.2f);
            string label = points >= 0 ? "+" + points : points.ToString();
            if (comboBonus > 0) label += "\n<size=60%>COMBO +" + comboBonus + "</size>";
            ShowPopup(label, c, target.transform.position + Vector3.up * 0.3f);
        }

        public void PlayImpact(Vector3 point, Vector3 normal)
        {
            Emit(point + normal * 0.02f, SparkColor, 8, 2.5f);
        }

        public void PlaySpawn(Target target)
        {
            Emit(target.transform.position, target.EffectColor * 0.8f, 6, 1.2f);
        }

        public void PlayExpire(Target target)
        {
            Emit(target.transform.position, new Color(0.5f, 0.5f, 0.6f), 6, 1f);
        }

        void Emit(Vector3 position, Color color, int count, float speed)
        {
            if (burstParticles == null) return;
            var p = new ParticleSystem.EmitParams
            {
                position = position,
                applyShapeToPosition = true,
                startColor = color,
            };
            for (int i = 0; i < count; i++)
            {
                p.velocity = Random.onUnitSphere * Random.Range(speed * 0.4f, speed);
                burstParticles.Emit(p, 1);
            }
        }

        public void ShowPopup(string text, Color color, Vector3 position)
        {
            if (popups == null) return;
            int i = nextPopup;
            nextPopup = (nextPopup + 1) % popups.Length;
            if (popupStart[i] < 0f) activePopups++;
            popups[i].text = text;
            popups[i].color = color;
            popupColor[i] = color;
            popupOrigin[i] = position;
            popupStart[i] = Time.time;
            popups[i].transform.position = position;
            popups[i].gameObject.SetActive(true);
        }

        void Update()
        {
            if (activePopups == 0) return;
            float now = Time.time;
            Vector3 viewPos = viewer != null ? viewer.position : Vector3.zero;
            for (int i = 0; i < popups.Length; i++)
            {
                if (popupStart[i] < 0f) continue;
                float t = (now - popupStart[i]) / popupDuration;
                if (t >= 1f)
                {
                    popupStart[i] = -1f;
                    popups[i].gameObject.SetActive(false);
                    activePopups--;
                    continue;
                }
                var tr = popups[i].transform;
                tr.position = popupOrigin[i] + Vector3.up * (popupRise * (1f - (1f - t) * (1f - t)));
                Vector3 away = tr.position - viewPos;
                if (away.sqrMagnitude > 0.0001f) tr.rotation = Quaternion.LookRotation(away, Vector3.up);
                Color c = popupColor[i];
                c.a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
                popups[i].color = c;
                float s = t < 0.15f ? Mathf.Lerp(0.6f, 1.15f, t / 0.15f) : Mathf.Lerp(1.15f, 1f, (t - 0.15f) / 0.85f);
                tr.localScale = new Vector3(s, s, s);
            }
        }
    }
}
