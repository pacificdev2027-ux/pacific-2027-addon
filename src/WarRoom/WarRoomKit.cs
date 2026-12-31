using System;
using System.Collections.Generic;
using System.Linq;
using SeaPower;
using UnityEngine;
using UnityEngine.UI;

namespace Pacific2027.WarRoom;

/// <summary>What the war room's pages are drawn with: boxes, texts, pictures, on Unity's own canvas. The preview tool (tools\warroom) has the same few calls on a bitmap.</summary>
internal sealed partial class WarRoomScreen
{
    private static Color Rgb(int c, int alpha = 255) => new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)alpha);

    private static void Light(Spot s, bool on)
    {
        if (s == null) return;
        if (s.Tint != null) s.Tint.color = on ? s.Lit : s.Plain;
        foreach (var (text, plain) in s.Texts) if (text != null) text.color = on ? Color.white : plain;
    }

    private static void Place(RectTransform r, Transform parent, float x, float y, float w, float h)
    {
        r.SetParent(parent, false); r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1); r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h);
    }

    private Image Box(float x, float y, float w, float h, Color c)
    {
        var i = new GameObject("Box").AddComponent<Image>(); i.color = c; i.raycastTarget = false; Place(i.rectTransform, _page, x, y, w, h); return i;
    }

    /// <summary>A text of any number of lines from the top down.</summary>
    private Text Put(string text, float x, float y, float w, int size, Color c, bool bold = false, Transform on = null)
    {
        var t = new GameObject("Text").AddComponent<Text>(); Place(t.rectTransform, on ?? _page, x, y, w, size * 1.4f);
        t.font = _sans; t.fontSize = size; t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal; t.color = c; t.alignment = TextAnchor.UpperLeft; t.raycastTarget = false; t.supportRichText = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow; t.text = text ?? ""; return t;
    }

    /// <summary>One line in the middle of a box by what the eye sees: its capitals are as far from the top as from the foot. Too long, it is cut. Side: -1 left, 0 middle, 1 right.</summary>
    private Text Mid(string text, float x, float y, float w, float h, int size, Color c, bool bold = false, int side = -1, Transform on = null)
    {
        var t = Put(text, x, y + h / 2 - ToCapitals(size, bold), w, size, c, bold, on);
        t.alignment = side < 0 ? TextAnchor.UpperLeft : side == 0 ? TextAnchor.UpperCenter : TextAnchor.UpperRight; t.horizontalOverflow = HorizontalWrapMode.Overflow;
        string s = t.text;
        for (int i = 0; i < 6 && s.Length > 1 && t.preferredWidth > w; i++)
        {
            s = s.Substring(0, Math.Max(1, Math.Min(s.Length - 1, (int)(s.Length * w / t.preferredWidth)))).TrimEnd(' ', ',', '·'); t.text = s + "…";
        }
        return t;
    }

    private readonly Dictionary<int, float> _capitals = new Dictionary<int, float>();
    /// <summary>From the top of a line to the middle of its capitals.</summary>
    private float ToCapitals(int size, bool bold)
    {
        int key = size * 2 + (bold ? 1 : 0); if (_capitals.TryGetValue(key, out float to)) return to;
        var style = bold ? FontStyle.Bold : FontStyle.Normal; float high = size * 0.711f, over = _sans.fontSize > 0 ? _sans.ascent / (float)_sans.fontSize : 0;
        if (over < 0.7f || over > 1.3f) over = 0.927f;
        _sans.RequestCharactersInTexture("H", size, style);
        if (_sans.GetCharacterInfo('H', out var h, size, style) && h.maxY > size * 0.4f && h.maxY < size) high = h.maxY;
        return _capitals[key] = over * size - high / 2;
    }

    /// <summary>The picture as large as fits in the middle of its frame; with fill, as large as covers the frame, its edges cut.</summary>
    private Graphic Picture(Texture2D of, float x, float y, float w, float h, bool fill = false)
    {
        if (of == null || of.width == 0 || of.height == 0) return null;
        var i = new GameObject("Picture").AddComponent<RawImage>(); i.texture = of; i.raycastTarget = false;
        float k = Math.Min(w / of.width, h / of.height), pw = of.width * k, ph = of.height * k;
        if (fill)
        {
            float cover = Math.Max(w / of.width, h / of.height), u = w / (of.width * cover), v = h / (of.height * cover);
            i.uvRect = new Rect((1 - u) / 2, (1 - v) / 2, u, v); pw = w; ph = h;
        }
        Place(i.rectTransform, _page, x + (w - pw) / 2, y + (h - ph) / 2, pw, ph); return i;
    }

    private Graphic Photo(string file, float x, float y, float w, float h) =>
        file == null ? null : Picture(Singleton<ResourceLoader>.Instance.getTexture2dResource(file, suppressError: true, preMultipliedAlpha: true), x, y, w, h, fill: true);
    private Graphic Unit(string unit, float x, float y, float w, float h) => Picture(Map.UnitPictures.Texture(unit), x, y, w, h);

    private void Graph(float[] values, float x, float y, float w, float h, Color c)
    {
        var g = new GameObject("Line").AddComponent<GraphLine>(); Place(g.rectTransform, _page, x, y, w, h); g.raycastTarget = false; g.color = c; g.Set(values);
    }

    private static float High(Text t) => t.preferredHeight;
    private static float Wide(Text t) => t.preferredWidth;
    private static void Move(Text t, float dx) => t.rectTransform.anchoredPosition += new Vector2(dx, 0);
    private static void Drop(Graphic g) { if (g == null) return; g.enabled = false; Destroy(g.gameObject); }

    private void Wipe()
    {
        for (int i = _page.childCount - 1; i >= 0; i--) { var c = _page.GetChild(i).gameObject; c.SetActive(false); Destroy(c); }
    }
}
