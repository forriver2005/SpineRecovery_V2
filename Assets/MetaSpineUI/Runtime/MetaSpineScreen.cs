using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace MetaSpine.UI
{
    /// <summary>
    /// Attached to the root of every generated screen prefab. Gives game code
    /// name-based access to texts, buttons, chips and bars, so the prefab
    /// hierarchy can be restyled without touching gameplay scripts.
    /// Node names follow the prefixes Txt_, Btn_, Chip_, Tab_, Bar_, Raw_.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MetaSpineScreen : MonoBehaviour
    {
        private readonly Dictionary<string, Transform> nodes = new Dictionary<string, Transform>();

        private void Awake() => Index();

        /// <summary>Rebuilds the name lookup. Call after adding or renaming children.</summary>
        public void Index()
        {
            nodes.Clear();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
            }
        }

        public Transform Find(string nodeName)
        {
            if (nodes.Count == 0) Index();
            return nodes.TryGetValue(nodeName, out Transform t) ? t : null;
        }

        public T Get<T>(string nodeName) where T : Component
        {
            Transform t = Find(nodeName);
            return t != null ? t.GetComponent<T>() : null;
        }

        public TMP_Text GetText(string nodeName) => Get<TMP_Text>(nodeName);

        public Button GetButton(string nodeName) => Get<Button>(nodeName);

        public void SetText(string nodeName, string value)
        {
            TMP_Text t = GetText(nodeName);
            if (t != null) t.text = value;
        }

        public void OnClick(string buttonName, UnityAction action)
        {
            Button b = GetButton(buttonName);
            if (b != null) b.onClick.AddListener(action);
        }

        public void SetActive(string nodeName, bool active)
        {
            Transform t = Find(nodeName);
            if (t != null) t.gameObject.SetActive(active);
        }

        public void SetInteractable(string buttonName, bool interactable)
        {
            Button b = GetButton(buttonName);
            if (b == null) return;
            b.interactable = interactable;
            CanvasGroup group = b.GetComponent<CanvasGroup>();
            if (group == null) group = b.gameObject.AddComponent<CanvasGroup>();
            group.alpha = interactable ? 1f : 0.45f;
        }

        /// <summary>Sets a Bar_ node's fill (0..1). The bar's child "Fill" is stretched by anchor.</summary>
        public void SetProgress(string barName, float value)
        {
            Transform bar = Find(barName);
            if (bar == null) return;
            RectTransform fill = bar.Find("Fill") as RectTransform;
            if (fill == null) return;
            fill.anchorMax = new Vector2(Mathf.Clamp01(value), 1f);
        }

        /// <summary>Recolors a phase chip, tab or bar and optionally its label text.</summary>
        public void SetPhase(string nodeName, TrainingPhase phase, bool active = true, string label = null)
        {
            Transform t = Find(nodeName);
            if (t == null) return;
            Image fill = t.Find("Fill")?.GetComponent<Image>();
            TMP_Text text = t.GetComponentInChildren<TMP_Text>(true);
            if (nodeName.StartsWith("Bar_"))
            {
                MetaSpineTheme.ApplyPhaseBar(t.Find("Track")?.GetComponent<Image>(), fill, phase);
                return;
            }
            MetaSpineTheme.ApplyPhase(fill, text, phase, active);
            if (text != null && label != null) text.text = label;
        }

        /// <summary>Shows a camera RenderTexture inside a Raw_ frame (e.g. the coach demo window).</summary>
        public void SetRenderTexture(string rawName, Texture texture)
        {
            RawImage raw = Get<RawImage>(rawName);
            if (raw == null) return;
            raw.texture = texture;
            raw.color = Color.white;
            raw.enabled = texture != null;
        }
    }
}
