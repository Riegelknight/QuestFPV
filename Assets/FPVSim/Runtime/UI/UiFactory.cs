using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace FPVSim
{
    /// <summary>Builds world-space uGUI elements in code (no prefabs). Text is TextMeshPro (SDF):
    /// crisp at any distance in VR and without the 1-pixel glyph boxes of the legacy Text.</summary>
    public static class UiFactory
    {
        static Font font;
        public static Font Font
        {
            get
            {
                if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return font;
            }
        }

        public static readonly Color PanelColor = new Color(0.06f, 0.07f, 0.09f, 1f);   // opaque: no passthrough shimmering through in MR
        public static readonly Color ButtonColor = new Color(0.16f, 0.18f, 0.22f, 1f);
        public static readonly Color ButtonHover = new Color(0.95f, 0.45f, 0.1f, 1f);
        public static readonly Color Accent = new Color(1f, 0.55f, 0.1f, 1f);

        /// <param name="sizePx">canvas size in canvas units</param>
        /// <param name="metresPerUnit">world size of one canvas unit</param>
        public static Canvas CreateWorldCanvas(string name, Transform parent, Vector2 sizePx, float metresPerUnit, int layer, bool overlayMaterial)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 4f;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = sizePx;
            rt.localScale = Vector3.one * metresPerUnit;
            if (overlayMaterial) go.AddComponent<UiOverlayMarker>();
            return canvas;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offMin, Vector2 offMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offMin; rt.offsetMax = offMax;
            return rt;
        }

        public static Image Panel(Transform parent, Color c, string name = "Panel")
        {
            var rt = Rect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = c;
            ApplyMaterial(img, parent);
            return img;
        }

        static TMP_FontAsset fontAsset;
        public static TMP_FontAsset FontAsset
        {
            get
            {
                if (fontAsset == null) fontAsset = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
                return fontAsset;
            }
        }

        static Material matWorld, matWorldOutline, matOverlay, matOverlayOutline;

        /// <summary>Font material: overlay (draws on top: OSD, menu) and/or with a dark outline (readable over any background).</summary>
        public static Material TextMaterial(bool overlay, bool outline)
        {
            ref Material slot = ref matWorld;
            if (overlay && outline) slot = ref matOverlayOutline;
            else if (overlay) slot = ref matOverlay;
            else if (outline) slot = ref matWorldOutline;
            if (slot != null) return slot;
            var baseMat = FontAsset != null ? FontAsset.material : null;
            if (baseMat == null) return null;
            var m = new Material(baseMat) { name = "TMP " + (overlay ? "Overlay" : "World") + (outline ? " Outline" : "") };
            var sh = Resources.Load<Material>("FPV/TMP" + (overlay ? "Overlay" : "World") + (outline ? "Outline" : ""));
            if (sh != null && sh.shader != null) m.shader = sh.shader;
            if (outline)
            {
                m.EnableKeyword("OUTLINE_ON");
                m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.22f);
                m.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0f, 0f, 0f, 0.9f));
                m.SetFloat(ShaderUtilities.ID_FaceDilate, 0.05f);
            }
            slot = m;
            return m;
        }

        static TextAlignmentOptions Align(TextAnchor a)
        {
            switch (a)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        public static TMP_Text Label(Transform parent, string text, int size, TextAnchor anchor, Color color,
                                     Vector2 anchorMin, Vector2 anchorMax, Vector2 offMin, Vector2 offMax)
        {
            var rt = Rect("Text", parent, anchorMin, anchorMax, offMin, offMax);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (FontAsset != null) t.font = FontAsset;
            t.fontSize = size;
            t.alignment = Align(anchor);
            t.color = color;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            bool overlay = parent.GetComponentInParent<UiOverlayMarker>() != null;
            if (overlay) { var m = TextMaterial(true, false); if (m != null) t.fontSharedMaterial = m; }
            t.text = text;
            return t;
        }

        /// <summary>Dark outline around the letters (OSD over bright sky / passthrough).</summary>
        public static void Outline(TMP_Text t)
        {
            bool overlay = t.GetComponentInParent<UiOverlayMarker>() != null;
            var m = TextMaterial(overlay, true);
            if (m != null) t.fontSharedMaterial = m;
        }

        /// <summary>Button usable with the laser pointer (trigger collider on the UI layer).</summary>
        public static VRButton Button(Transform parent, string text, Rect r, Action onClick, int fontSize = 30)
        {
            var rt = Rect("Btn_" + text, parent, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);
            rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(r.x, -r.y);
            rt.sizeDelta = new Vector2(r.width, r.height);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = ButtonColor;
            ApplyMaterial(img, parent);
            var label = Label(rt, text, fontSize, TextAnchor.MiddleCenter, Color.white, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));
            var col = rt.gameObject.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(r.width, r.height, 10f);
            col.center = new Vector3(r.width * 0.5f, -r.height * 0.5f, 0f);
            var b = rt.gameObject.AddComponent<VRButton>();
            b.image = img; b.label = label; b.onClick = onClick;
            return b;
        }

        static void ApplyMaterial(Graphic g, Transform anyParent)
        {
            var marker = anyParent.GetComponentInParent<UiOverlayMarker>();
            if (marker != null) g.material = MaterialLib.UIOverlay;
        }
    }

    /// <summary>Marks a canvas whose graphics draw on top of the world (OSD, menus).</summary>
    public class UiOverlayMarker : MonoBehaviour { }

    public class VRButton : MonoBehaviour
    {
        public Image image;
        public TMP_Text label;
        public Action onClick;
        public Color normal = UiFactory.ButtonColor;
        public bool highlighted;
        public bool disabled;     // greyed out, does not react to clicks
        // greyed out: almost the panel's own dark, and grey text - clearly not selectable (before: the same grey as a
        // normal button with white text)
        static readonly Color DimColor = new Color(0.085f, 0.095f, 0.115f, 1f);
        static readonly Color DimText = new Color(0.4f, 0.42f, 0.46f, 1f);
        bool hover;
        float hoverTime;

        Color? hoverColor;

        /// <summary>Hover in the colour of the hand that points at it (null = the default hover colour).</summary>
        public void SetHover(bool h, Color? color = null)
        {
            if (h) { hoverTime = Time.unscaledTime; hoverColor = color; }
            hover = h;
            Refresh();
        }

        void LateUpdate()
        {
            if (hover && Time.unscaledTime - hoverTime > 0.1f) { hover = false; Refresh(); }
        }

        public void Refresh()
        {
            if (image) image.color = disabled ? DimColor : hover ? (hoverColor ?? UiFactory.ButtonHover) : (highlighted ? new Color(0.25f, 0.4f, 0.25f, 1f) : normal);
            if (label) { var tc = disabled ? DimText : Color.white; if (label.color != tc) label.color = tc; }
        }

        public void Click()
        {
            if (disabled) return;
            try { onClick?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
